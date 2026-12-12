using System;
using System.Collections.Generic;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    public enum ExecutionStatus
    {
        NotStarted, // Created or reset; Execution.Start has not been called.
        Running, // Started and not finished. Between two Execution.Step calls this is also "paused".
        Finished,
        Failed,
        Stopped, // Ended by Execution.Stop The last values stay readable.
    }

    public sealed class RuntimeError(string message, TextSpan span)
    {
        public readonly string message = message;
        public readonly TextSpan span = span;

        public int Line => span.Line;
        public override string ToString() => $"runtime error {span.Line}:{span.Column}: {message}";
    }

    sealed class TinyRuntimeException(TextSpan span, string message) : Exception(message)
    {
        public readonly TextSpan span = span;
    }

    public sealed class ExecutionOptions
    {
        public int maxSteps = 100_000;
        public int maxStepsPerTick = 10_000;
    }

    /// The state of one run of a CompiledScript the statement pointer (one of explicit frames),
    /// the variable values keyed by declaration, the status
    /// and the error. It never throws on script behavior; failures end up in Step-wise by design:
    /// runs exactly one statement (or one loop / if header)
    /// and returns, leaving the pointer on the next one. is just a loop over it.
    public sealed partial class Execution
    {
        public CompiledScript Program { get; private set; }
        public readonly ExecutionOptions options;
        public readonly Flow main = new();

        readonly Dictionary<VariableSymbol, object> _values = new();
        readonly object[] _inputs;
        // Values written in this run, kept after their scope ends: what the Inspector shows.
        readonly Dictionary<VariableSymbol, object> _shown = new();
        // The values of block variables whose block has ended: entering the block again (a loop's next
        // iteration too) gives them back. A variable is only reset by its own "= value" (or by Start).
        readonly Dictionary<VariableSymbol, object> _kept = new();

        /// <summary>Pass this as an input to use the in row's default value instead.</summary>
        public static readonly object useDefault = new();

        /// <summary>
        /// The objects of the code's "link T name" lines, by variable name. Filled by the engine
        /// layer; a missing entry is null (none).
        /// </summary>
        public readonly Dictionary<string, object> refs = new();

        ExecutionStatus _status;
        bool _endPending, _advancing;

        public ExecutionStatus Status
        {
            get => _status;
            private set
            {
                if (_status == ExecutionStatus.Running && value != ExecutionStatus.Running) _endPending = true;
                _status = value;
            }
        }

        /// <summary>Raised once when a run ends: finished, failed, stopped (also by a new start) or reset. Check <see cref="Status"/>.</summary>
        public event Action<Execution> Ended;

        void RaiseEnded()
        {
            if (!_endPending || _advancing) return;
            _endPending = false;
            Ended?.Invoke(this);
        }
        public RuntimeError Error { get; private set; }
        /// <summary>Statements executed since the last <see cref="Start"/>.</summary>
        public int StepCount { get; private set; }
        /// <summary>Counts <see cref="Start"/> calls, so a task from an earlier run can tell it was restarted.</summary>
        public int RunId { get; private set; }

        public Execution(CompiledScript program, ExecutionOptions options = null)
        {
            Program = program ?? throw new ArgumentNullException(nameof(program));
            this.options = options ?? new ExecutionOptions();
            _inputs = new object[program.inputs.Count];
        }

        // ---- Lifecycle ----------------------------------------------------------------------

        /// <summary>
        /// Puts the pointer before the first statement and runs from there. Variables keep the values they
        /// hold (from earlier runs, or set by hand): only a "= value" in the code, or <see cref="Reset"/>,
        /// resets one. Inputs are taken by position (checked now) and given to their in variables at
        /// once (the caller always overwrites them); a missing (or too short) list uses the in rows'
        /// default values, as the Inspector's ▶ does.
        /// </summary>
        public void Start(IReadOnlyList<object> inputs = null)
        {
            if (Status == ExecutionStatus.Running) Stop();
            ClearPointer();
            RunId++;
            Status = ExecutionStatus.Running;
            try
            {
                foreach (HeaderRow row in Program.script.Header)
                    if (row.Symbol != null && !_values.ContainsKey(row.Symbol)) _values[row.Symbol] = KeptOrDefault(row.Symbol);
                TakeInputs(inputs);

                main.Push(Enter(main, new BlockFrame(null, Program.script.Statements, Program.rootLocals)));
                Settle(main);
                UpdateStatus();
            }
            catch (Exception e)
            {
                Fail(e, new(0, 0, 1, 1));
            }
            RaiseEnded();
        }

        /// <summary>
        /// Plays on from the pointer when there is one (a run paused, or a pointer set by hand), with new
        /// inputs: they overwrite the in variables. Without a pointer it starts from the top. Debug or
        /// not, as asked. Returns false when there was no pointer (it started instead).
        /// </summary>
        public bool Resume(IReadOnlyList<object> inputs = null, bool debug = true)
        {
            if (Status != ExecutionStatus.Running)
            {
                if (debug) StartDebug(inputs);
                else Start(inputs);
                return false;
            }
            try
            {
                TakeInputs(inputs);
            }
            catch (Exception e)
            {
                Fail(e, new(0, 0, 1, 1));
                return true;
            }
            IsDebug = debug;
            Continue();
            return true;
        }

        /// <summary>Checks the inputs and gives each in variable its value now (and to its row's line, when it runs).</summary>
        void TakeInputs(IReadOnlyList<object> inputs)
        {
            for (int i = 0; i < Program.inputRows.Count; i++)
            {
                HeaderRow row = Program.inputRows[i];
                object value;
                if (inputs != null && i < inputs.Count && !ReferenceEquals(inputs[i], useDefault))
                {
                    if (!RuntimeValues.Fits(inputs[i], row.Symbol.type, out value))
                        throw new TinyRuntimeException(row.Span,
                            $"Input {i + 1} ('{row.Symbol.name}') must be {row.Symbol.type.name}, but got {Describe(inputs[i])}");
                }
                else
                {
                    value = RowDefault(row);
                }
                _inputs[i] = value;
                _values[row.Symbol] = value;
                if (_shown.ContainsKey(row.Symbol)) _shown[row.Symbol] = value;
            }
            if (inputs != null && inputs.Count > Program.inputRows.Count)
                throw new TinyRuntimeException(new(0, 0, 1, 1),
                    $"The script takes {Program.inputRows.Count} input(s), but {inputs.Count} were given");
        }

        /// <summary>
        /// No pointer and no tasks any more; the values stay. The values of block variables (the main
        /// flow's and the tasks') are kept aside, so their blocks get them back when entered again.
        /// </summary>
        void ClearPointer()
        {
            ParkValues();
            main.Clear();
            StopTasks();
            _tasks.Clear();
            Current = main;
            _shown.Clear();
            Error = null;
            StepCount = 0;
            IsPaused = false;
            IsDebug = false;
            BreakpointLine = 0;
        }

        void ParkValues()
        {
            var locals = new List<VariableSymbol>();
            foreach (KeyValuePair<VariableSymbol, object> kv in _values)
                if (kv.Key.kind == VariableKind.Local) locals.Add(kv.Key);
            foreach (VariableSymbol v in locals)
            {
                _kept[v] = _values[v];
                _values.Remove(v);
            }
            foreach (ForkTask t in _tasks)
            {
                if (t.flow.vars == null) continue;
                foreach (KeyValuePair<VariableSymbol, object> kv in t.flow.vars) _kept[kv.Key] = kv.Value;
                t.flow.vars.Clear();
            }
        }
        /// <summary>
        /// Like <see cref="Start"/>, but in debug mode: the run pauses itself before a statement on a
        /// line of <see cref="Breakpoints"/> (see <see cref="BreakpointLine"/>). A run started with
        /// <see cref="Start"/> ignores breakpoints.
        /// </summary>
        public void StartDebug(IReadOnlyList<object> inputs = null)
        {
            Start(inputs);
            IsDebug = true;
        }

        /// <summary>Started with <see cref="StartDebug"/>: breakpoints pause it.</summary>
        public bool IsDebug { get; private set; }

        /// <summary>
        /// The breakpoint lines (1-based source lines). The owner may keep and change this collection
        /// while the run goes; only a debug run reads it.
        /// </summary>
        public ICollection<int> Breakpoints { get; set; } = new HashSet<int>();

        /// <summary>The line of the breakpoint the run is paused at, or 0.</summary>
        public int BreakpointLine { get; private set; }

        /// <summary>
        /// True (and the run is paused) when <paramref name="flow"/>'s next statement is on a breakpoint
        /// line it hasn't stopped at yet.
        /// </summary>
        bool HitsBreakpoint(Flow flow)
        {
            if (!IsDebug || Breakpoints == null || Breakpoints.Count == 0) return false;
            Statement next = flow.CurrentStatement;
            if (next == null) return false;
            int line = next.Span.Line;
            if (line == flow.heldLine || !Breakpoints.Contains(line)) return false;
            flow.heldLine = line;
            BreakpointLine = line;
            IsPaused = true;
            return true;
        }

        /// <summary>Back to <see cref="ExecutionStatus.NotStarted"/>: no pointer, and every variable back to default(T).</summary>
        public void Reset()
        {
            main.Clear();
            StopTasks();
            _tasks.Clear();
            Current = main;
            _values.Clear();
            _shown.Clear();
            _kept.Clear();
            Array.Clear(_inputs, 0, _inputs.Length);
            Status = ExecutionStatus.NotStarted;
            Error = null;
            StepCount = 0;
            IsPaused = false;
            IsDebug = false;
            BreakpointLine = 0;
            RaiseEnded();
        }

        static string Describe(object v) => v == null ? "null" : v.GetType().Name;

        object RowDefault(HeaderRow row)
        {
            if (row.Default == null) return RuntimeValues.Default(row.Symbol.type);
            return Evaluate(row.Default);
        }

        /// <summary>
        /// Runs exactly one statement (a loop or if header counts as one) and stops on the next: the
        /// Inspector's ⏭. Works while paused. A flow that is waiting gets its wait's step instead (0.1 s of a
        /// Seconds; most other waits end) and moves on once the wait is over.
        /// Returns true while the run can continue.
        /// </summary>
        public bool Step()
        {
            if (Status != ExecutionStatus.Running) return false;
            _advancing = true;
            try
            {
                // Every flow (the main flow, then each running task in start order) moves by one statement;
                // a flow that is waiting steps its wait instead.
                foreach (Flow flow in Flows())
                {
                    if (Status != ExecutionStatus.Running) break;
                    if (flow.Wait != null)
                    {
                        Current = flow;
                        try
                        {
                            if (!flow.Wait.IsOver) flow.Wait.Step();
                            StepCount++;
                        }
                        catch (Exception e)
                        {
                            Fail(e, flow.Wait?.Span ?? new(0, 0, 1, 1));
                        }
                        finally
                        {
                            Current = main;
                        }
                    }
                    else if (CanRun(flow))
                    {
                        StepFlow(flow);
                    }
                }
                FinishOverWaits();
                RecheckWatchers();
                UpdateStatus();
            }
            finally
            {
                _advancing = false;
            }
            ReportProgress();
            RaiseEnded();
            return Status == ExecutionStatus.Running;
        }

        /// <summary>Executes the unit the main pointer is on. A wait statement starts its wait and returns.</summary>
        bool StepUnit()
        {
            if (Status != ExecutionStatus.Running) return false;
            if (CanRun(main)) StepFlow(main);
            UpdateStatus();
            return Status == ExecutionStatus.Running;
        }

        static bool CanRun(Flow flow) => !flow.IsFinished && flow.Wait == null;

        /// <summary>One unit of one flow.</summary>
        void StepFlow(Flow flow)
        {
            Statement at = flow.CurrentStatement;
            Current = flow;
            BreakpointLine = 0;
            if (at != null) flow.heldLine = at.Span.Line;
            try
            {
                ExecuteUnit(flow);
                StepCount++;
                Settle(flow);
            }
            catch (Exception e)
            {
                Fail(e, at != null ? at.Span : new(0, 0, 1, 1));
            }
            finally
            {
                Current = main;
            }
        }

        /// <summary>The run is finished when the main flow and every task have ended, unless <see cref="Repeats"/> starts it over.</summary>
        void UpdateStatus()
        {
            if (Status != ExecutionStatus.Running) return;
            if (!main.IsFinished || main.Wait != null) return;
            foreach (ForkTask t in _tasks)
                if (t.IsRunning) return;
            if (Repeats?.Invoke() == true) StartOver();
            else
            {
                ParkValues();
                Status = ExecutionStatus.Finished;
            }
        }

        /// <summary>
        /// Asked when the run would finish: true starts it over from the top instead, as one run (a TinyEvent's
        /// implicit loop while it has subscribers). The variables keep their values; tasks of the round before have ended.
        /// </summary>
        public Func<bool> Repeats { get; set; }

        /// <summary>Counts the rounds a <see cref="Repeats"/> run started over.</summary>
        public int Round { get; private set; }

        void StartOver()
        {
            ParkValues();
            main.Clear();
            _tasks.Clear();
            Current = main;
            RunId++;
            Round++;
            main.Push(Enter(main, new BlockFrame(null, Program.script.Statements, Program.rootLocals)));
            Settle(main);
        }

        /// <summary>Raised by an 'invoke' statement (a TinyEvent), inside it: <see cref="GetOutputs"/> has the values to publish.</summary>
        public event Action<Execution> Invoked;

        /// <summary>True between <see cref="Pause"/> and <see cref="Continue"/>: <see cref="Tick"/> does nothing.</summary>
        public bool IsPaused { get; private set; }

        public void Pause()
        {
            if (Status == ExecutionStatus.Running) IsPaused = true;
        }

        /// <summary>Unpauses. A coroutine runs on at once (see <see cref="Advance"/>).</summary>
        public void Continue()
        {
            IsPaused = false;
            BreakpointLine = 0;
            if (Program.kind.RunsOverTime()) Advance();
        }

        /// <summary>0..1: what the main code set its 'prog' to (clamped), 1 once the run has finished. See <see cref="CompiledScript.script"/>'s UsesProgress.</summary>
        public float Progress => Status == ExecutionStatus.Finished ? 1 : Clamp01(main.Progress);

        /// <summary>Raised after a <see cref="Tick"/>, <see cref="Step"/> or <see cref="RunToEnd"/> that changed <see cref="Progress"/>, with the new value.</summary>
        public event Action<float> ProgressChanged;

        float _reportedProgress;

        void ReportProgress()
        {
            float progress = Progress;
            if (progress == _reportedProgress) return;
            _reportedProgress = progress;
            ProgressChanged?.Invoke(progress);
        }

        internal static float Clamp01(float f) => float.IsNaN(f) ? 0 : f < 0 ? 0 : f > 1 ? 1 : f;

        /// <summary>The wait the main flow is in, or null.</summary>
        public TinyWait CurrentWait => Status == ExecutionStatus.Running ? main.Wait : null;

        /// <summary>
        /// Runs every flow that can run (the waits that are over first), the flows taking turns one statement
        /// each, until each one waits or ends. A wait that ends calls this itself, so a script resumes inside the
        /// call that ended its wait. Does nothing while paused, held by <see cref="Gate"/> or already running;
        /// after <see cref="ExecutionOptions.maxStepsPerTick"/> statements without a wait the run yields to the next tick.
        /// </summary>
        public void Advance()
        {
            if (!_advancing && Status == ExecutionStatus.Running && !IsPaused && MayResume())
            {
                _advancing = true;
                try
                {
                    RunFlows();
                }
                finally
                {
                    _advancing = false;
                }
                ReportProgress();
            }
            RaiseEnded();
        }

        void RunFlows()
        {
            int budget = options.maxStepsPerTick;
            while (Status == ExecutionStatus.Running && !IsPaused)
            {
                bool moved = FinishOverWaits();
                moved |= RecheckWatchers();
                foreach (Flow flow in Flows())
                {
                    if (Status != ExecutionStatus.Running || IsPaused) break;
                    if (!CanRun(flow)) continue;
                    if (HitsBreakpoint(flow)) break;
                    if (budget-- <= 0)
                    {
                        YieldFlows();
                        break;
                    }
                    StepFlow(flow);
                    moved = true;
                }
                if (!moved && !StartedOver()) break;
            }
            UpdateStatus();
        }

        /// <summary>Lets a run that has ended start over (<see cref="Repeats"/>). True when it did, so it runs on.</summary>
        bool StartedOver()
        {
            int round = Round;
            UpdateStatus();
            return Round != round;
        }

        /// <summary>
        /// One tick of this run's <see cref="Ticker"/> (<paramref name="deltaTime"/> scaled seconds for its
        /// ticking waits; a shared ticker ticks every run on it), then <see cref="Advance"/>. Does nothing while paused.
        /// </summary>
        public ExecutionStatus Tick(float deltaTime)
        {
            Ticker.Tick(deltaTime);
            Advance();
            return Status;
        }

        /// <summary>
        /// Steps until the run finishes or fails, at most <see cref="ExecutionOptions.maxSteps"/>
        /// statements per call; past that the run fails with a runtime error instead of freezing.
        /// A debug run (<see cref="StartDebug"/>) also stops, paused and still running, at a breakpoint;
        /// calling this again continues it.
        /// </summary>
        public ExecutionStatus RunToEnd()
        {
            IsPaused = false;
            BreakpointLine = 0;
            int budget = options.maxSteps;
            while (Status == ExecutionStatus.Running)
            {
                if (CanRun(main) && HitsBreakpoint(main)) break;
                if (budget-- <= 0)
                {
                    Statement at = main.CurrentStatement;
                    Error = new(
                        $"Stopped after {options.maxSteps} statements without finishing. Is there an endless loop?",
                        at != null ? at.Span : new(0, 0, 1, 1));
                    Status = ExecutionStatus.Failed;
                    break;
                }
                StepUnit();
                if (Status != ExecutionStatus.Running) break;
                if (main.Wait != null)
                {
                    Error = new("This script waits: only a TinyCoroutine can run it", main.Wait.Statement.Span);
                    Status = ExecutionStatus.Failed;
                }
                else if (_tasks.Count > 0)
                {
                    Error = new("This script forks: only a TinyCoroutine can run it", _tasks[0].ForkStatement.Span);
                    Status = ExecutionStatus.Failed;
                }
            }
            ReportProgress();
            RaiseEnded();
            return Status;
        }

        void Fail(Exception e, TextSpan fallback)
        {
            if (e is TinyRuntimeException tre)
                Error = new(tre.Message, tre.span);
            else
                Error = new("Internal runtime error: " + e.GetType().Name + ": " + e.Message, fallback);
            Status = ExecutionStatus.Failed;
            // The pointers stay to show where it failed; their waits stop listening.
            main.Wait?.Release();
            foreach (ForkTask t in _tasks) t.flow.Wait?.Release();
        }

        // ---- State access -------------------------------------------------------------------

        /// <summary>The statement the pointer is on, or null when nothing is running.</summary>
        public Statement CurrentStatement => Status == ExecutionStatus.Running ? main.CurrentStatement : null;

        /// <summary>True while the variable is in scope (it exists from its scope's entry until the scope ends).</summary>
        public bool TryGetValue(VariableSymbol variable, out object value) => _values.TryGetValue(variable, out value);

        /// <summary>
        /// The value a variable holds in this run, declared or not: in scope (the main flow or a task), or
        /// kept from its block's last end. False when its block was never entered in this run.
        /// </summary>
        public bool TryGetSlot(VariableSymbol variable, out object value)
        {
            if (_values.TryGetValue(variable, out value)) return true;
            foreach (ForkTask t in _tasks)
            {
                Flow f = t.flow;
                if (f.vars != null && f.vars.TryGetValue(variable, out value)) return true;
            }
            return _kept.TryGetValue(variable, out value);
        }

        public object GetValue(VariableSymbol variable) =>
            _values.TryGetValue(variable, out object v) ? v : throw new InvalidOperationException($"'{variable.name}' is not in scope");

        /// <summary>
        /// Changes a variable's value, at any time (the Inspector's value fields): its live value wherever
        /// it is in scope (the main flow or a task), and the value shown for it. A variable whose block
        /// isn't entered keeps the value for when it is. The value must fit its type.
        /// </summary>
        public void SetValue(VariableSymbol variable, object value)
        {
            if (variable == null) throw new ArgumentNullException(nameof(variable));
            if (!RuntimeValues.Fits(value, variable.type, out object converted))
                throw new ArgumentException($"'{variable.name}' is {variable.type.name}, not {Describe(value)}");
            bool found = false;
            if (_values.ContainsKey(variable)) { _values[variable] = converted; found = true; }
            if (_kept.ContainsKey(variable)) { _kept[variable] = converted; found = true; }
            foreach (ForkTask t in _tasks)
            {
                Flow f = t.flow;
                if (f.vars != null && f.vars.ContainsKey(variable)) { f.vars[variable] = converted; found = true; }
                if (f.captured != null && f.captured.ContainsKey(variable)) { f.captured[variable] = converted; found = true; }
            }
            // Not entered yet: a row lives with the shared values, a block variable waits for its block.
            if (!found)
            {
                if (variable.kind == VariableKind.Local) _kept[variable] = converted;
                else _values[variable] = converted;
            }
            // A variable set before its declaration ran stays undeclared (it keeps no shown value of its own).
            if (_shown.ContainsKey(variable)) _shown[variable] = converted;
            if (watchers.Count > 0 && Status == ExecutionStatus.Running && Program.kind.RunsOverTime())
            {
                NotifyWritten(variable);
                Advance();
            }
        }

        /// <summary>
        /// Sets the object of a link variable (the Inspector's object field, also during a run): what its
        /// "link T name" line, or its in row, gives from now on, and its value if it is declared already.
        /// </summary>
        public void SetRef(VariableSymbol variable, object obj)
        {
            if (variable == null || !variable.isRef) throw new ArgumentException("Not a link variable");
            if (!RuntimeValues.Fits(obj, variable.type, out object fitted))
                throw new ArgumentException($"'{variable.name}' is {variable.type.name}, not {Describe(obj)}");
            if (variable.kind == VariableKind.Input)
            {
                for (int i = 0; i < Program.inputs.Count && i < _inputs.Length; i++)
                    if (Program.inputs[i] == variable) _inputs[i] = fitted;
            }
            else
            {
                refs[variable.name] = fitted;
            }
            if (_values.ContainsKey(variable)) _values[variable] = fitted;
            if (_shown.ContainsKey(variable)) _shown[variable] = fitted;
        }

        /// <summary>The variables in scope right now, with their values.</summary>
        public IEnumerable<KeyValuePair<VariableSymbol, object>> Values => _values;

        /// <summary>
        /// Writes a variable as seen from the flow that is running: a task's own block variables and
        /// its captured copies live in the task; everything else (top-level variables and rows) is shared.
        /// </summary>
        void Write(VariableSymbol v, object value)
        {
            Flow f = Current;
            if (watchers.Count > 0) NotifyWritten(v);
            if (v.kind == VariableKind.Progress)
            {
                f.Progress = ToFloat(value);
                if (f.Task != null) _tasksChanged = true;
                return;
            }
            if (f.vars != null && f.vars.ContainsKey(v)) f.vars[v] = value;
            else if (f.captured != null && f.captured.ContainsKey(v)) f.captured[v] = value;
            else _values[v] = value;
            _shown[v] = value;
        }

        bool TryRead(VariableSymbol v, out object value)
        {
            Flow f = Current;
            if (v.kind == VariableKind.Progress)
            {
                value = f.Progress;
                return true;
            }
            if (f.vars != null && f.vars.TryGetValue(v, out value)) return true;
            if (f.captured != null && f.captured.TryGetValue(v, out value)) return true;
            return _values.TryGetValue(v, out value);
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
            if (!TryGetSlot(variable, out value)) value = _shown[variable];
            return true;
        }

        /// <summary>Ends a running run: no pointer any more. The values stay (until <see cref="Reset"/>).</summary>
        public void Stop()
        {
            if (Status != ExecutionStatus.Running) return;
            ParkValues();
            main.Clear();
            StopTasks();
            Status = ExecutionStatus.Stopped;
            RaiseEnded();
        }

        /// <summary>The out values by position (their current values: final once the run has finished).</summary>
        public object[] GetOutputs()
        {
            var result = new object[Program.outputs.Count];
            for (int i = 0; i < result.Length; i++)
                result[i] = _values.TryGetValue(Program.outputs[i], out object v) ? v : RuntimeValues.Default(Program.outputs[i].type);
            return result;
        }

        /// <summary>The input values the current run was started with, by position.</summary>
        public IReadOnlyList<object> Inputs => _inputs;

        // ---- Frames -------------------------------------------------------------------------

        Dictionary<VariableSymbol, object> StoreOf(Flow flow) => flow.vars ?? _values;

        Frame Enter(Flow flow, Frame f)
        {
            Dictionary<VariableSymbol, object> store = StoreOf(flow);
            foreach (VariableSymbol v in f.locals) store[v] = KeptOrDefault(v);
            return f;
        }

        /// <summary>The value a variable had when its block last ended in this run, else default(T).</summary>
        object KeptOrDefault(VariableSymbol v) => _kept.TryGetValue(v, out object value) ? value : RuntimeValues.Default(v.type);

        void Leave(Flow flow)
        {
            Frame f = flow.Pop();
            // The main code's own variables (link rows too) stay while its forks may still run: the run's end parks them.
            if (flow == main && flow.IsFinished) return;
            Dictionary<VariableSymbol, object> store = StoreOf(flow);
            foreach (VariableSymbol v in f.locals)
            {
                if (store.TryGetValue(v, out object value)) _kept[v] = value;
                store.Remove(v);
            }
        }

        void PushBlock(Flow flow, Block block) =>
            flow.Push(Enter(flow, new BlockFrame(block, block.Statements, Program.LocalsOf(block))));

        /// <summary>
        /// Makes every zero-cost move (leaving finished blocks, entering loops) until the innermost
        /// frame points at something that takes a step, or the flow has finished. A waiting flow stays
        /// where it is, so the wait's variables stay in scope; it settles when the wait is over.
        /// </summary>
        void Settle(Flow flow)
        {
            SettleFrames(flow);
            if (flow.IsFinished && flow.Task != null) _tasksChanged = true;
        }

        void SettleFrames(Flow flow)
        {
            while (!flow.IsFinished && flow.Wait == null)
            {
                switch (flow.Top)
                {
                    case BlockFrame b:
                        if (b.IsDone) { Leave(flow); continue; }
                        if (b.Current is WhileStatement w)
                        {
                            b.index++;
                            flow.Push(new WhileFrame(w));
                            continue;
                        }
                        if (b.Current is ForStatement f)
                        {
                            b.index++;
                            flow.Push(Enter(flow, new ForFrame(f, Program.LocalsOf(f))));
                            continue;
                        }
                        if (b.Current is ErrorStatement) { b.index++; continue; }
                        return;

                    case WhileFrame wf:
                        if (wf.phase == LoopPhase.Body) { wf.phase = LoopPhase.Condition; continue; }
                        return;

                    case ForFrame ff:
                        if (ff.phase == LoopPhase.Body)
                        {
                            ff.phase = ff.loop.Step != null ? LoopPhase.Step : LoopPhase.Condition;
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
                    Statement s = b.statements[b.index];
                    b.index++;
                    if (s is IfStatement i) ExecuteIf(flow, i);
                    else ExecuteSimple(flow, s);
                    break;
                }

                case WhileFrame w:
                    if (EvaluateBool(w.loop.Condition))
                    {
                        w.phase = LoopPhase.Body;
                        PushBlock(flow, w.loop.Body);
                    }
                    else
                    {
                        Leave(flow);
                    }
                    break;

                case ForFrame f when f.loop.Collection != null:
                    ExecuteForIn(flow, f);
                    break;

                case ForFrame f:
                    switch (f.phase)
                    {
                        case LoopPhase.Initializer:
                            ExecuteSimple(flow, f.loop.Initializer);
                            f.phase = LoopPhase.Condition;
                            break;
                        case LoopPhase.Step:
                            ExecuteSimple(flow, f.loop.Step);
                            f.phase = LoopPhase.Condition;
                            break;
                        default:
                            if (f.loop.Condition == null || EvaluateBool(f.loop.Condition))
                            {
                                f.phase = LoopPhase.Body;
                                PushBlock(flow, f.loop.Body);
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

        /// <summary>
        /// for (x in list): the first step takes a copy of the items; then each header step gives the loop
        /// variables the next item and runs the body, until none is left. A frame rebuilt by an edit or a
        /// pointer move takes the items again and goes on after the item the loop variable holds.
        /// </summary>
        void ExecuteForIn(Flow flow, ForFrame f)
        {
            VariableSymbol item = ((VariableDeclaration)f.loop.Initializer).Symbol;
            if (f.phase == LoopPhase.Initializer || f.items == null)
            {
                f.items = Collections.Snapshot(Evaluate(f.loop.Collection), item.type.kind == TypeKind.Pair);
                f.position = 0;
                if (f.phase != LoopPhase.Initializer && TryRead(item, out object at))
                    for (int i = 0; i < f.items.Length; i++)
                        if (ValuesEqual(f.items[i], at)) { f.position = i + 1; break; }
                f.phase = LoopPhase.Condition;
                return;
            }
            if (f.position >= f.items.Length)
            {
                Leave(flow);
                return;
            }
            Write(item, f.items[f.position]);
            if (f.loop.KeySymbol != null) Write(f.loop.KeySymbol, ((TinyPair)f.items[f.position]).key);
            if (f.loop.ValueSymbol != null) Write(f.loop.ValueSymbol, ((TinyPair)f.items[f.position]).value);
            f.position++;
            f.phase = LoopPhase.Body;
            PushBlock(flow, f.loop.Body);
        }

        /// <summary>Leaves the blocks of the innermost loop's body (their variables keep their last values), so the loop frame is on top.</summary>
        void LeaveToLoop(Flow flow, TextSpan at)
        {
            while (!flow.IsFinished && !(flow.Top is WhileFrame) && !(flow.Top is ForFrame)) Leave(flow);
            if (flow.IsFinished) throw new TinyRuntimeException(at, "'break' or 'continue' outside a loop");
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
            if (s.WaitCall != null)
            {
                // The wait starts, and the statement runs at once with its progress (0, or 1 when there
                // is nothing to wait for); then again on every frame of the wait, and when it ends.
                BeginWait(flow, s, s.WaitCall);
                RunWaitStatement(s);
                return;
            }
            switch (s)
            {
                case VariableDeclaration d:
                    ExecuteDeclaration(d);
                    break;
                case Assignment a:
                    ExecuteAssignment(a);
                    break;
                case TupleAssignment t:
                    ExecuteTupleAssignment(t);
                    break;
                case ExpressionStatement e:
                    if (e.Expression is ForkExpression fork)
                    {
                        StartFork(fork, s, null);
                        break;
                    }
                    Evaluate(e.Expression);
                    break;
                case RowStatement r:
                    ExecuteRow(r.Row);
                    break;
                case InvokeStatement _:
                    Invoked?.Invoke(this);
                    break;
                case ReturnStatement _:
                    ParkValues();
                    main.Clear();
                    StopTasks();
                    break;
                case BreakStatement _:
                    LeaveToLoop(flow, s.Span);
                    Leave(flow); // the loop itself
                    break;
                case ContinueStatement _:
                    LeaveToLoop(flow, s.Span); // the loop's phase is Body: settling runs its step (for), then its condition
                    break;
                case StopStatement st when st.IsFork:
                    flow.Task.Stop();
                    break;
                case StopStatement st:
                    foreach (Expression t in st.Tasks)
                    {
                        object stopped = Evaluate(t);
                        if (stopped is List<TaskHandle> list)
                            foreach (TaskHandle h in list.ToArray()) h?.Stop();
                        else (stopped as TaskHandle)?.Stop();
                    }
                    break;
                case ErrorStatement _:
                    break;
                default:
                    throw new TinyRuntimeException(s.Span, "This statement can't run here");
            }
        }

        /// <summary>
        /// Runs the statement of a wait (again): its wait call gives the progress of the flow's wait, or 1
        /// once the wait is over. The checker keeps side effects out of it, so running it again is safe.
        /// </summary>
        void RunWaitStatement(Statement s)
        {
            switch (s)
            {
                case VariableDeclaration d:
                    Write(d.Symbol, Evaluate(d.Initializer));
                    break;
                case Assignment a:
                    ExecuteAssignment(a);
                    break;
                case ExpressionStatement e when e.Expression != s.WaitCall:
                    Evaluate(e.Expression);
                    break;
                case ExpressionStatement e when Current.Task?.Fork.Wait == e.Expression:
                    // "fork wait …": the task's progress is the wait's.
                    Write(Program.script.Progress, Evaluate(e.Expression));
                    break;
            }
        }

        /// <summary>An in row takes the input the run was started with; an out row its literal or computed value.</summary>
        void ExecuteRow(HeaderRow row)
        {
            object value;
            if (!row.IsOutput) value = row.Index < _inputs.Length ? _inputs[row.Index] : RowDefault(row);
            else if (row.Computed != null) value = Evaluate(row.Computed);
            else value = RowDefault(row);
            Write(row.Symbol, value);
        }

        static TinyRuntimeException NotYet(TextSpan span, string what) => new(span, $"{what} needs the coroutine runner, which this interpreter doesn't have yet");

        void ExecuteDeclaration(VariableDeclaration d)
        {
            VariableSymbol v = d.Symbol;
            object value;
            if (d.Compound != null)
            {
                // "int o += g": works on the value the slot holds (kept, set by hand, or default(T)).
                if (!TryRead(v, out _)) Write(v, RuntimeValues.Default(v.type));
                ExecuteAssignment(d.Compound);
                return;
            }
            switch (d.Initializer)
            {
                case null when d.IsRef:
                    refs.TryGetValue(v.name, out value);
                    if (!RuntimeValues.Fits(value, v.type, out value))
                        throw new TinyRuntimeException(d.Span, $"The link object of '{v.name}' is not {v.type.name}");
                    break;
                case null:
                    // "int x" declares without touching the value: the slot already holds default(T) from its
                    // block's entry, or whatever was set in it since (by hand, or before a pointer moved back).
                    if (!TryRead(v, out value)) value = RuntimeValues.Default(v.type);
                    break;
                case ForkExpression fork:
                    value = StartFork(fork, d, v);
                    break;
                default:
                    value = Evaluate(d.Initializer);
                    break;
            }
            Write(v, value);
        }

        /// <summary>The values of the tuple assignment running now, read by its targets' <see cref="TupleItemExpression"/>s.</summary>
        object[] _tupleValues;

        /// <summary>(a, b) = F(…): the function's values (an object[], see TinyLangBuilder.Ret), then each target, left to right.</summary>
        void ExecuteTupleAssignment(TupleAssignment t)
        {
            if (!(Evaluate(t.Value) is object[] values) || values.Length != t.Count)
                throw new TinyRuntimeException(t.Value.Span, $"This didn't give {t.Count} values");
            object[] saved = _tupleValues;
            _tupleValues = values;
            try
            {
                foreach (Assignment a in t.Targets) ExecuteAssignment(a);
            }
            finally { _tupleValues = saved; }
        }

        void ExecuteAssignment(Assignment a)
        {
            VariableSymbol v = a.Symbol;
            if (a.Value is ForkExpression fork)
            {
                Write(v, StartFork(fork, a, v));
                return;
            }
            PropertySymbol p = a.Property;
            object obj = a.Object != null ? Evaluate(a.Object) : null;
            if (a.SetsValue && !TryRead(v, out obj)) throw new TinyRuntimeException(a.Target.Span, $"'{v.name}' is not in scope");
            object index = a.Index != null ? Evaluate(a.Index) : null;
            object right = Evaluate(a.Value);
            if (a.Operator == AssignmentOperator.Assign)
            {
                Store(a, obj, index, right);
                return;
            }

            object current;
            TinyType type;
            if (a.Index != null)
            {
                current = Collections.Get(obj, index, a.Object.Type, a.Index.Span);
                type = a.Object.Type.ElementType;
            }
            else if (p != null)
            {
                current = Get(p, obj, a.Target.Span);
                type = p.type;
            }
            else
            {
                TryRead(v, out current);
                type = v.type;
            }
            TinyType rightType = a.Value.ConvertedType;
            object result;
            if (a.IsStringConcat)
            {
                result = (string)current + ValueText.Of(right, rightType);
            }
            else if (a.OperatorFunction != null)
            {
                result = CallHost(a.OperatorFunction, [current, right], a.OperatorSpan);
                result = Convert(result, a.OperatorFunction.returnType, type);
            }
            else
            {
                BinaryOperator op;
                switch (a.Operator)
                {
                    case AssignmentOperator.Add:
                    case AssignmentOperator.Increment: op = BinaryOperator.Add; break;
                    case AssignmentOperator.Subtract:
                    case AssignmentOperator.Decrement: op = BinaryOperator.Subtract; break;
                    case AssignmentOperator.Multiply: op = BinaryOperator.Multiply; break;
                    case AssignmentOperator.Power: op = BinaryOperator.Power; break;
                    default: op = BinaryOperator.Divide; break;
                }
                bool asInt = type == TinyType.@int && rightType == TinyType.@int;
                result = asInt
                    ? (object)IntArithmetic(op, (int)current, (int)right, a.OperatorSpan)
                    : FloatArithmetic(op, ToFloat(current), ToFloat(right));
                result = Convert(result, asInt ? TinyType.@int : TinyType.@float, type);
            }
            Store(a, obj, index, result);
        }

        /// <summary>Into the variable, list[i] / map[key], or obj's property (a value type's changed copy goes back into the variable).</summary>
        void Store(Assignment a, object obj, object index, object value)
        {
            if (a.Index != null)
            {
                Collections.Set(obj, index, value, a.Object.Type, a.Index.Span);
                return;
            }
            if (a.Property == null)
            {
                Write(a.Symbol, value);
                return;
            }
            object changed = CallHost(a.Property.setter, [obj, value], a.Target.Span);
            if (a.Symbol != null && !a.SetsValue) Write(a.Symbol, changed);
        }
    }
}
