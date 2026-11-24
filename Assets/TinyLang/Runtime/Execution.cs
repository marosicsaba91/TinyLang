using System;
using System.Collections.Generic;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    public enum ExecutionStatus
    {
        /// <summary>Created or reset; <see cref="Execution.Start"/> has not been called.</summary>
        NotStarted,
        /// <summary>Started and not finished. Between two <see cref="Execution.Step"/> calls this is also "paused".</summary>
        Running,
        Finished,
        /// <summary>Stopped by a runtime error, see <see cref="Execution.Error"/>.</summary>
        Failed,
        /// <summary>Ended by <see cref="Execution.Stop"/>. The last values stay readable.</summary>
        Stopped,
    }

    public sealed class RuntimeError
    {
        public readonly string Message;
        /// <summary>The code that failed: an expression, or the statement the pointer was on.</summary>
        public readonly TextSpan Span;

        public RuntimeError(string message, TextSpan span)
        {
            Message = message;
            Span = span;
        }

        public int Line => Span.Line;
        public override string ToString() => $"runtime error {Span.Line}:{Span.Column}: {Message}";
    }

    /// <summary>Thrown inside the interpreter only; <see cref="Execution"/> turns it into a <see cref="RuntimeError"/>.</summary>
    sealed class TinyRuntimeException : Exception
    {
        public readonly TextSpan Span;

        public TinyRuntimeException(TextSpan span, string message) : base(message)
        {
            Span = span;
        }
    }

    public sealed class ExecutionOptions
    {
        /// <summary>
        /// <see cref="Execution.RunToEnd"/> fails with a runtime error after this many statements, so an
        /// endless loop can't freeze the game. Loop and if headers count as statements.
        /// </summary>
        public int MaxSteps = 100_000;

        /// <summary>
        /// <see cref="Execution.Tick"/> runs at most this many statements per frame without a wait, then
        /// yields to the next frame, so a coroutine loop that never waits can't freeze the game.
        /// </summary>
        public int MaxStepsPerTick = 10_000;
    }

    /// <summary>
    /// The state of one run of a <see cref="CompiledScript"/>: the statement pointer (one
    /// <see cref="Flow"/> of explicit frames), the variable values keyed by declaration, the status
    /// and the error. It never throws on script behavior; failures end up in <see cref="Error"/>.
    ///
    /// Step-wise by design: <see cref="Step"/> runs exactly one statement (or one loop / if header)
    /// and returns, leaving the pointer on the next one. <see cref="RunToEnd"/> is just a loop over it.
    /// </summary>
    public sealed partial class Execution
    {
        public readonly CompiledScript Program;
        public readonly ExecutionOptions Options;
        public readonly Flow Main = new Flow();

        readonly Dictionary<VariableSymbol, object> _values = new Dictionary<VariableSymbol, object>();
        readonly object[] _inputs;
        // Values written in this run, kept after their scope ends: what the Inspector shows.
        readonly Dictionary<VariableSymbol, object> _shown = new Dictionary<VariableSymbol, object>();

        /// <summary>Pass this as an input to use the [In] row's default value instead.</summary>
        public static readonly object UseDefault = new object();

        /// <summary>
        /// The objects of the code's "T name = @UniRef" lines, by variable name. Filled by the engine
        /// layer; a missing entry is null (none).
        /// </summary>
        public readonly Dictionary<string, object> UniRefs = new Dictionary<string, object>();

        public ExecutionStatus Status { get; private set; }
        public RuntimeError Error { get; private set; }
        /// <summary>Statements executed since the last <see cref="Start"/>.</summary>
        public int StepCount { get; private set; }
        /// <summary>Counts <see cref="Start"/> calls, so a handle from an earlier run can tell it was restarted.</summary>
        public int RunId { get; private set; }

        public Execution(CompiledScript program, ExecutionOptions options = null)
        {
            Program = program ?? throw new ArgumentNullException(nameof(program));
            Options = options ?? new ExecutionOptions();
            _inputs = new object[program.Inputs.Count];
        }

        // ---- Lifecycle ----------------------------------------------------------------------

        /// <summary>
        /// Resets everything and puts the pointer before the first statement. Inputs are bound by
        /// position; a missing (or too short) list uses the [In] rows' default values, as the
        /// Inspector's ▶ does. [Out] variables start at their row's default value.
        /// </summary>
        public void Start(IReadOnlyList<object> inputs = null)
        {
            Reset();
            RunId++;
            Status = ExecutionStatus.Running;
            try
            {
                for (int i = 0; i < Program.InputRows.Count; i++)
                {
                    HeaderRow row = Program.InputRows[i];
                    object value;
                    if (inputs != null && i < inputs.Count && !ReferenceEquals(inputs[i], UseDefault))
                    {
                        if (!RuntimeValues.Fits(inputs[i], row.Symbol.Type, out value))
                            throw new TinyRuntimeException(row.Span,
                                $"Input {i + 1} ('{row.Symbol.Name}') must be {row.Symbol.Type.Name}, but got {Describe(inputs[i])}");
                    }
                    else
                    {
                        value = RowDefault(row);
                    }
                    Write(row.Symbol, value);
                    _inputs[i] = value;
                }
                if (inputs != null && inputs.Count > Program.InputRows.Count)
                    throw new TinyRuntimeException(new TextSpan(0, 0, 1, 1),
                        $"The script takes {Program.InputRows.Count} input(s), but {inputs.Count} were given");
                foreach (HeaderRow row in Program.OutputRows)
                    Write(row.Symbol, RowDefault(row));

                Main.Push(Enter(new BlockFrame(null, Program.Script.Statements, Program.RootLocals)));
                Settle(Main);
                if (Main.IsFinished) Status = ExecutionStatus.Finished;
            }
            catch (Exception e)
            {
                Fail(e, new TextSpan(0, 0, 1, 1));
            }
        }

        /// <summary>Back to <see cref="ExecutionStatus.NotStarted"/>: no pointer, no values.</summary>
        public void Reset()
        {
            Main.Clear();
            _values.Clear();
            _shown.Clear();
            Array.Clear(_inputs, 0, _inputs.Length);
            Status = ExecutionStatus.NotStarted;
            Error = null;
            StepCount = 0;
            IsPaused = false;
        }

        static string Describe(object v) => v == null ? "null" : v.GetType().Name;

        object RowDefault(HeaderRow row)
        {
            if (row.Default == null || row.Default is UniRefExpression) return RuntimeValues.Default(row.Symbol.Type);
            return Evaluate(row.Default);
        }

        /// <summary>
        /// Runs exactly one statement (a loop or if header counts as one) and stops on the next: the
        /// Inspector's ⏭. Works while paused. When the run is waiting, the step finishes the wait
        /// instead (a blocking C# coroutine is advanced by one of its own steps), so the pointer moves on.
        /// Returns true while the run can continue.
        /// </summary>
        public bool Step()
        {
            if (Status != ExecutionStatus.Running) return false;
            if (Main.Wait != null)
            {
                Statement at = Main.Wait.Statement;
                try
                {
                    if (SkipWait(Main.Wait)) Main.Wait = null;
                    StepCount++;
                    if (Main.Wait == null && Main.IsFinished) Status = ExecutionStatus.Finished;
                }
                catch (Exception e)
                {
                    Fail(e, at.Span);
                }
                return Status == ExecutionStatus.Running;
            }
            return StepUnit();
        }

        /// <summary>Executes the unit the pointer is on. A wait statement starts its wait and returns.</summary>
        bool StepUnit()
        {
            if (Status != ExecutionStatus.Running) return false;
            Statement at = Main.CurrentStatement;
            try
            {
                ExecuteUnit(Main);
                StepCount++;
                Settle(Main);
                if (Main.IsFinished && Main.Wait == null) Status = ExecutionStatus.Finished;
            }
            catch (Exception e)
            {
                Fail(e, at != null ? at.Span : new TextSpan(0, 0, 1, 1));
            }
            return Status == ExecutionStatus.Running;
        }

        /// <summary>True between <see cref="Pause"/> and <see cref="Continue"/>: <see cref="Tick"/> does nothing.</summary>
        public bool IsPaused { get; private set; }

        public void Pause()
        {
            if (Status == ExecutionStatus.Running) IsPaused = true;
        }

        public void Continue() => IsPaused = false;

        /// <summary>The wait the run is in, or null.</summary>
        public ActiveWait CurrentWait => Status == ExecutionStatus.Running ? Main.Wait : null;

        /// <summary>
        /// Advances a coroutine run by one frame: first the current wait gets <paramref name="deltaTime"/>
        /// (scaled seconds), then statements run until the next wait starts, the run ends, or
        /// <see cref="ExecutionOptions.MaxStepsPerTick"/> statements ran without waiting, in which case the
        /// run yields to the next frame instead of freezing the game. Does nothing while paused.
        /// </summary>
        public ExecutionStatus Tick(float deltaTime)
        {
            if (Status != ExecutionStatus.Running || IsPaused) return Status;
            if (Main.Wait != null)
            {
                Statement at = Main.Wait.Statement;
                try
                {
                    if (!AdvanceWait(Main.Wait, deltaTime)) return Status;
                    Main.Wait = null;
                    if (Main.IsFinished) Status = ExecutionStatus.Finished;
                }
                catch (Exception e)
                {
                    Fail(e, at.Span);
                    return Status;
                }
            }
            for (int budget = Options.MaxStepsPerTick; budget > 0 && Status == ExecutionStatus.Running && Main.Wait == null && !IsPaused; budget--)
                StepUnit();
            return Status;
        }

        /// <summary>
        /// Steps until the run finishes or fails, at most <see cref="ExecutionOptions.MaxSteps"/>
        /// statements per call; past that the run fails with a runtime error instead of freezing.
        /// </summary>
        public ExecutionStatus RunToEnd()
        {
            int budget = Options.MaxSteps;
            while (Status == ExecutionStatus.Running)
            {
                if (budget-- <= 0)
                {
                    Statement at = Main.CurrentStatement;
                    Error = new RuntimeError(
                        $"Stopped after {Options.MaxSteps} statements without finishing. Is there an endless loop?",
                        at != null ? at.Span : new TextSpan(0, 0, 1, 1));
                    Status = ExecutionStatus.Failed;
                    break;
                }
                StepUnit();
                if (Main.Wait != null)
                {
                    Error = new RuntimeError("This script waits: only a TinyCoroutine can run it", Main.Wait.Statement.Span);
                    Status = ExecutionStatus.Failed;
                }
            }
            return Status;
        }

        void Fail(Exception e, TextSpan fallback)
        {
            if (e is TinyRuntimeException tre)
                Error = new RuntimeError(tre.Message, tre.Span);
            else
                Error = new RuntimeError("Internal runtime error: " + e.GetType().Name + ": " + e.Message, fallback);
            Status = ExecutionStatus.Failed;
        }

        // ---- State access -------------------------------------------------------------------

        /// <summary>The statement the pointer is on, or null when nothing is running.</summary>
        public Statement CurrentStatement => Status == ExecutionStatus.Running ? Main.CurrentStatement : null;

        /// <summary>True while the variable is in scope (it exists from its scope's entry until the scope ends).</summary>
        public bool TryGetValue(VariableSymbol variable, out object value) => _values.TryGetValue(variable, out value);

        public object GetValue(VariableSymbol variable) =>
            _values.TryGetValue(variable, out object v) ? v : throw new InvalidOperationException($"'{variable.Name}' is not in scope");

        /// <summary>Changes a live value (the Inspector edits values while paused). The value must fit the variable's type.</summary>
        public void SetValue(VariableSymbol variable, object value)
        {
            if (!_values.ContainsKey(variable)) throw new InvalidOperationException($"'{variable.Name}' is not in scope");
            if (!RuntimeValues.Fits(value, variable.Type, out object converted))
                throw new ArgumentException($"'{variable.Name}' is {variable.Type.Name}, not {Describe(value)}");
            Write(variable, converted);
        }

        /// <summary>The variables in scope right now, with their values.</summary>
        public IEnumerable<KeyValuePair<VariableSymbol, object>> Values => _values;

        void Write(VariableSymbol v, object value)
        {
            _values[v] = value;
            _shown[v] = value;
        }

        /// <summary>
        /// The value to show for a variable: its live value while in scope, otherwise the last value it
        /// had in this run. False when its declaration hasn't run yet (or nothing ran).
        /// </summary>
        public bool TryGetShownValue(VariableSymbol variable, out object value)
        {
            if (!_shown.ContainsKey(variable))
            {
                value = null;
                return false;
            }
            if (!_values.TryGetValue(variable, out value)) value = _shown[variable];
            return true;
        }

        /// <summary>Ends a running run. Its last values stay readable until <see cref="Start"/> or <see cref="Reset"/>.</summary>
        public void Stop()
        {
            if (Status != ExecutionStatus.Running) return;
            Main.Clear();
            Status = ExecutionStatus.Stopped;
        }

        /// <summary>The [Out] values by position (their current values: final once the run has finished).</summary>
        public object[] GetOutputs()
        {
            var result = new object[Program.Outputs.Count];
            for (int i = 0; i < result.Length; i++)
                result[i] = _values.TryGetValue(Program.Outputs[i], out object v) ? v : RuntimeValues.Default(Program.Outputs[i].Type);
            return result;
        }

        /// <summary>The input values the current run was started with, by position.</summary>
        public IReadOnlyList<object> Inputs => _inputs;

        // ---- Frames -------------------------------------------------------------------------

        Frame Enter(Frame f)
        {
            foreach (VariableSymbol v in f.Locals) _values[v] = RuntimeValues.Default(v.Type);
            return f;
        }

        void Leave(Flow flow)
        {
            Frame f = flow.Pop();
            foreach (VariableSymbol v in f.Locals) _values.Remove(v);
        }

        void PushBlock(Flow flow, Block block) =>
            flow.Push(Enter(new BlockFrame(block, block.Statements, Program.LocalsOf(block))));

        /// <summary>
        /// Makes every zero-cost move (leaving finished blocks, entering loops) until the innermost
        /// frame points at something that takes a step, or the flow has finished.
        /// </summary>
        void Settle(Flow flow)
        {
            while (!flow.IsFinished)
            {
                switch (flow.Top)
                {
                    case BlockFrame b:
                        if (b.IsDone) { Leave(flow); continue; }
                        if (b.Current is WhileStatement w)
                        {
                            b.Index++;
                            flow.Push(new WhileFrame(w));
                            continue;
                        }
                        if (b.Current is ForStatement f)
                        {
                            b.Index++;
                            flow.Push(Enter(new ForFrame(f, Program.LocalsOf(f))));
                            continue;
                        }
                        if (b.Current is ErrorStatement) { b.Index++; continue; }
                        return;

                    case WhileFrame wf:
                        if (wf.Phase == LoopPhase.Body) { wf.Phase = LoopPhase.Condition; continue; }
                        return;

                    case ForFrame ff:
                        if (ff.Phase == LoopPhase.Body)
                        {
                            ff.Phase = ff.Loop.Step != null ? LoopPhase.Step : LoopPhase.Condition;
                            continue;
                        }
                        return;

                    default:
                        return;
                }
            }
        }

        /// <summary>Executes the unit the innermost frame points at. The flow must be settled.</summary>
        void ExecuteUnit(Flow flow)
        {
            switch (flow.Top)
            {
                case BlockFrame b:
                {
                    Statement s = b.Statements[b.Index];
                    b.Index++;
                    if (s is IfStatement i) ExecuteIf(flow, i);
                    else ExecuteSimple(flow, s);
                    break;
                }

                case WhileFrame w:
                    if (EvaluateBool(w.Loop.Condition))
                    {
                        w.Phase = LoopPhase.Body;
                        PushBlock(flow, w.Loop.Body);
                    }
                    else
                    {
                        Leave(flow);
                    }
                    break;

                case ForFrame f:
                    switch (f.Phase)
                    {
                        case LoopPhase.Initializer:
                            ExecuteSimple(flow, f.Loop.Initializer);
                            f.Phase = LoopPhase.Condition;
                            break;
                        case LoopPhase.Step:
                            ExecuteSimple(flow, f.Loop.Step);
                            f.Phase = LoopPhase.Condition;
                            break;
                        default:
                            if (f.Loop.Condition == null || EvaluateBool(f.Loop.Condition))
                            {
                                f.Phase = LoopPhase.Body;
                                PushBlock(flow, f.Loop.Body);
                            }
                            else
                            {
                                Leave(flow);
                            }
                            break;
                    }
                    break;
            }
        }

        /// <summary>The whole if / else if / else decision is one step; then the chosen block runs.</summary>
        void ExecuteIf(Flow flow, IfStatement s)
        {
            foreach (IfBranch branch in s.Branches)
            {
                if (EvaluateBool(branch.Condition))
                {
                    PushBlock(flow, branch.Body);
                    return;
                }
            }
            if (s.Else != null) PushBlock(flow, s.Else);
        }

        // ---- Simple statements --------------------------------------------------------------

        void ExecuteSimple(Flow flow, Statement s)
        {
            switch (s)
            {
                case VariableDeclaration d:
                    ExecuteDeclaration(d);
                    break;
                case Assignment a:
                    ExecuteAssignment(a);
                    break;
                case ExpressionStatement e:
                    if (e.Expression is ForkExpression fork) throw NotYet(fork.Span, "'fork'");
                    if (e.Expression is CallExpression call && call.Function != null && call.Function.Kind != FunctionKind.Normal)
                    {
                        BeginWait(flow, s, call);
                        break;
                    }
                    Evaluate(e.Expression);
                    break;
                case ErrorStatement _:
                    break;
                default:
                    throw new TinyRuntimeException(s.Span, "This statement can't run here");
            }
        }

        static TinyRuntimeException NotYet(TextSpan span, string what) =>
            new TinyRuntimeException(span, $"{what} needs the coroutine runner, which this interpreter doesn't have yet");

        void ExecuteDeclaration(VariableDeclaration d)
        {
            VariableSymbol v = d.Symbol;
            object value;
            switch (d.Initializer)
            {
                case null:
                    value = RuntimeValues.Default(v.Type);
                    break;
                case UniRefExpression _:
                    UniRefs.TryGetValue(v.Name, out value);
                    if (!RuntimeValues.Fits(value, v.Type, out value))
                        throw new TinyRuntimeException(d.Span, $"The @UniRef object of '{v.Name}' is not {v.Type.Name}");
                    break;
                case ForkExpression fork:
                    throw NotYet(fork.Span, "'fork'");
                default:
                    value = Evaluate(d.Initializer);
                    break;
            }
            Write(v, value);
        }

        void ExecuteAssignment(Assignment a)
        {
            if (a.Value is ForkExpression fork) throw NotYet(fork.Span, "'fork'");
            VariableSymbol v = a.Symbol;
            object right = Evaluate(a.Value);
            if (a.Operator == AssignmentOperator.Assign)
            {
                Write(v, right);
                return;
            }

            object current = _values[v];
            TinyType rightType = a.Value.ConvertedType;
            object result;
            if (a.IsStringConcat)
            {
                result = (string)current + ValueText.Of(right, rightType);
            }
            else if (a.OperatorFunction != null)
            {
                result = CallHost(a.OperatorFunction, new[] { current, right }, a.OperatorSpan);
                result = Convert(result, a.OperatorFunction.ReturnType, v.Type);
            }
            else
            {
                BinaryOperator op;
                switch (a.Operator)
                {
                    case AssignmentOperator.Add: op = BinaryOperator.Add; break;
                    case AssignmentOperator.Subtract: op = BinaryOperator.Subtract; break;
                    case AssignmentOperator.Multiply: op = BinaryOperator.Multiply; break;
                    default: op = BinaryOperator.Divide; break;
                }
                bool asInt = v.Type == TinyType.Int && rightType == TinyType.Int;
                result = asInt
                    ? (object)IntArithmetic(op, (int)current, (int)right, a.OperatorSpan)
                    : FloatArithmetic(op, ToFloat(current), ToFloat(right));
                result = Convert(result, asInt ? TinyType.Int : TinyType.Float, v.Type);
            }
            Write(v, result);
        }
    }
}
