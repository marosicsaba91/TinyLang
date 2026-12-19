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

    /// The state of one run of a CompiledScript: the statement pointer (one of explicit frames), the
    /// variable values in fixed slots, the status and the error. It never throws on script behavior.
    /// Step-wise by design: Step runs exactly one statement (or one loop / if header) and returns, leaving
    /// the pointer on the next one. A run allocates its frames, value stores and waits once and reuses them.
    public sealed partial class Execution
    {
        public CompiledScript Program { get; private set; }
        public readonly ExecutionOptions options;
        public readonly Flow main = new();

        /// <summary>The values of the rows and of the main flow's variables (a task's own are in its flow).</summary>
        internal Slots shared;
        readonly object[] _inputs;
        // Values written in this run, kept after their scope ends: what the Inspector shows.
        Slots _shown;
        // The values of block variables whose block has ended: entering the block again (a loop's next
        // iteration too) gives them back. A variable is only reset by its own "= value" (or by Start).
        Slots _kept;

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
            shared = new Slots(program.SlotCount);
            _shown = new Slots(program.SlotCount);
            _kept = new Slots(program.SlotCount);
            main.Prepare(program);
            _waitObjects = new TinyWait[program.waitCount];
            _forkFlows = new Flow[program.forkCount];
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
                for (int i = 0; i < Program.rows.Length; i++)
                {
                    int s = Program.rowSlots[i];
                    if (!shared.has[s]) KeptOrDefault(shared, s);
                }
                TakeInputs(inputs);

                PushBlock(main, Program.root);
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
                    if (!RuntimeValues.Fits(inputs[i], row.symbol.type, out value))
                        throw new TinyRuntimeException(row.span,
                            $"Input {i + 1} ('{row.symbol.name}') must be {row.symbol.type.name}, but got {Describe(inputs[i])}");
                }
                else
                {
                    value = RowDefault(row);
                }
                _inputs[i] = value;
                int s = Program.SlotOf(row.symbol);
                shared.Set(s, row.symbol.type, value);
                if (_shown.has[s]) _shown.Set(s, row.symbol.type, value);
            }
            if (inputs != null && inputs.Count > Program.inputRows.Count)
                throw new TinyRuntimeException(new(0, 0, 1, 1),
                    $"The script takes {Program.inputRows.Count} input(s), but {inputs.Count} were given");
        }

        internal int InputCount => _inputs.Length;
        internal object InputAt(int i) => _inputs[i];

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
            _taskFlows.Clear();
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
            foreach (int s in Program.localSlots)
            {
                if (!shared.has[s]) continue;
                _kept.Take(s, shared);
                shared.Drop(s);
            }
            foreach (Flow flow in _taskFlows)
            {
                Slots vars = flow.vars;
                for (int s = 0; s < vars.Count; s++)
                    if (vars.has[s]) _kept.Take(s, vars);
                vars.Clear();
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
            int line = next.span.Line;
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
            _taskFlows.Clear();
            Current = main;
            shared.Clear();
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

        internal static string Describe(object v) => v == null ? "null" : v.GetType().Name;

        internal object RowDefault(HeaderRow row)
        {
            if (row.@default == null) return RuntimeValues.Default(row.symbol.type);
            return Program.rowDefaults[row](this);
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
            List<Flow> flows = RentFlows();
            try
            {
                // Every flow (the main flow, then each running task in start order) moves by one statement;
                // a flow that is waiting steps its wait instead.
                foreach (Flow flow in flows)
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
                ReturnFlows();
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
            if (at != null) flow.heldLine = at.span.Line;
            try
            {
                ExecuteUnit(flow);
                StepCount++;
                Settle(flow);
            }
            catch (Exception e)
            {
                Fail(e, at != null ? at.span : new(0, 0, 1, 1));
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
        /// main loop while broadcasting). The variables keep their values; tasks of the round before have ended.
        /// </summary>
        public Func<bool> Repeats { get; set; }

        /// <summary>A TinyEvent's 'subscribers': how many C# listeners it has.</summary>
        public int Subscribers { get; private set; }

        /// <summary>Sets <see cref="Subscribers"/>: a 'wait until' that reads it checks again.</summary>
        internal void SetSubscribers(int count)
        {
            if (count == Subscribers) return;
            Subscribers = count;
            if (watchers.Count > 0 && Status == ExecutionStatus.Running && Program.script.subscribers != null)
            {
                NotifyWritten(Program.script.subscribers);
                Advance();
            }
        }

        /// <summary>Counts the rounds a <see cref="Repeats"/> run started over.</summary>
        public int Round { get; private set; }

        void StartOver()
        {
            ParkValues();
            main.Clear();
            _tasks.Clear();
            _taskFlows.Clear();
            Current = main;
            RunId++;
            Round++;
            PushBlock(main, Program.root);
            Settle(main);
        }

        /// <summary>Raised by an 'invoke' statement (a TinyEvent), inside it: <see cref="GetOutputs"/> has the values to publish.</summary>
        public event Action<Execution> Invoked;

        internal void RaiseInvoked() => Invoked?.Invoke(this);

        /// <summary>'return': the whole run ends at once, its tasks too.</summary>
        internal void ReturnAll()
        {
            ParkValues();
            main.Clear();
            StopTasks();
        }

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
                List<Flow> flows = RentFlows();
                try
                {
                    foreach (Flow flow in flows)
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
                }
                finally
                {
                    ReturnFlows();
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
                        at != null ? at.span : new(0, 0, 1, 1));
                    Status = ExecutionStatus.Failed;
                    break;
                }
                StepUnit();
                if (Status != ExecutionStatus.Running) break;
                if (main.Wait != null)
                {
                    Error = new("This script waits: only a TinyCoroutine can run it", main.Wait.Statement.span);
                    Status = ExecutionStatus.Failed;
                }
                else if (_tasks.Count > 0)
                {
                    Error = new("This script forks: only a TinyCoroutine can run it", _tasks[0].ForkStatement.span);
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

        int Slot(VariableSymbol v) => v == null ? -1 : Program.SlotOf(v);

        /// <summary>True while the variable is in scope (it exists from its scope's entry until the scope ends).</summary>
        public bool TryGetValue(VariableSymbol variable, out object value)
        {
            int s = Slot(variable);
            if (s >= 0 && shared.has[s])
            {
                value = shared.Get(s, variable.type);
                return true;
            }
            value = null;
            return false;
        }

        /// <summary>
        /// The value a variable holds in this run, declared or not: in scope (the main flow or a task), or
        /// kept from its block's last end. False when its block was never entered in this run.
        /// </summary>
        public bool TryGetSlot(VariableSymbol variable, out object value)
        {
            value = null;
            int s = Slot(variable);
            if (s < 0) return false;
            if (shared.has[s])
            {
                value = shared.Get(s, variable.type);
                return true;
            }
            foreach (Flow f in _taskFlows)
                if (f.vars.has[s])
                {
                    value = f.vars.Get(s, variable.type);
                    return true;
                }
            if (!_kept.has[s]) return false;
            value = _kept.Get(s, variable.type);
            return true;
        }

        public object GetValue(VariableSymbol variable) =>
            TryGetValue(variable, out object v) ? v : throw new InvalidOperationException($"'{variable.name}' is not in scope");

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
            int s = Slot(variable);
            if (s < 0) return;
            TinyType t = variable.type;
            bool found = false;
            if (shared.has[s]) { shared.Set(s, t, converted); found = true; }
            if (_kept.has[s]) { _kept.Set(s, t, converted); found = true; }
            foreach (Flow f in _taskFlows)
            {
                if (f.vars.has[s]) { f.vars.Set(s, t, converted); found = true; }
                if (f.captured.has[s]) { f.captured.Set(s, t, converted); found = true; }
            }
            // Not entered yet: a row lives with the shared values, a block variable waits for its block.
            if (!found) (variable.kind == VariableKind.Local ? _kept : shared).Set(s, t, converted);
            // A variable set before its declaration ran stays undeclared (it keeps no shown value of its own).
            if (_shown.has[s]) _shown.Set(s, t, converted);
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
            if (SharedState.Problem(variable, obj) is string problem) throw new ArgumentException(problem);
            if (variable.kind == VariableKind.Input)
            {
                for (int i = 0; i < Program.inputs.Count && i < _inputs.Length; i++)
                    if (Program.inputs[i] == variable) _inputs[i] = fitted;
            }
            else
            {
                refs[variable.name] = fitted;
            }
            int s = Slot(variable);
            if (s < 0) return;
            if (shared.has[s]) shared.Set(s, variable.type, fitted);
            if (_shown.has[s]) _shown.Set(s, variable.type, fitted);
        }

        /// <summary>The variables in scope right now, with their values.</summary>
        public IEnumerable<KeyValuePair<VariableSymbol, object>> Values
        {
            get
            {
                for (int s = 0; s < shared.Count; s++)
                    if (shared.has[s])
                        yield return new(Program.slotSymbols[s], shared.Get(s, Program.slotSymbols[s].type));
            }
        }

        // ---- Writes from the compiled code --------------------------------------------------

        internal void SetInt(Slots st, int s, int value, VariableSymbol v)
        {
            st.cells[s].i = value;
            st.has[s] = true;
            _shown.cells[s].i = value;
            Touched(s, v);
        }

        internal void SetFloat(Slots st, int s, float value, VariableSymbol v)
        {
            st.cells[s].f = value;
            st.has[s] = true;
            _shown.cells[s].f = value;
            Touched(s, v);
        }

        internal void SetObj(Slots st, int s, object value, VariableSymbol v)
        {
            st.cells[s].o = value;
            st.cells[s].owned = false;
            st.has[s] = true;
            _shown.cells[s].o = value;
            Touched(s, v);
        }

        /// <summary>
        /// A struct variable written with its C# type: the value goes into the box the slot owns, so after
        /// the first write the variable never allocates (a struct written with a = would box every time).
        /// </summary>
        internal void SetStruct<T>(Slots st, int s, T value, VariableSymbol v) where T : struct
        {
            ref Cell c = ref st.cells[s];
            if (c.owned && c.o is T) System.Runtime.CompilerServices.Unsafe.Unbox<T>(c.o) = value;
            else
            {
                c.o = value;
                c.owned = true;
            }
            st.has[s] = true;
            _shown.cells[s].o = c.o;
            Touched(s, v);
        }

        internal void SetBoxed(Slots st, int s, object value, VariableSymbol v)
        {
            st.Set(s, v.type, value);
            _shown.cells[s] = st.cells[s];
            Touched(s, v);
        }

        /// <summary>A declaration without a value ran: the value it holds is now shown.</summary>
        internal void Touched(Slots st, int s, VariableSymbol v)
        {
            _shown.cells[s] = st.cells[s];
            Touched(s, v);
        }

        void Touched(int s, VariableSymbol v)
        {
            _shown.has[s] = true;
            if (watchers.Count > 0) NotifyWritten(v);
        }

        internal void SetProgress(float value, VariableSymbol v)
        {
            if (watchers.Count > 0) NotifyWritten(v);
            Flow f = Current;
            f.Progress = value;
            if (f.Task != null) _tasksChanged = true;
        }

        /// <summary>A variable's value as seen from <paramref name="flow"/> (its task's own variables and copies first).</summary>
        internal object ReadIn(Flow flow, VariableSymbol v)
        {
            if (v.kind == VariableKind.Progress) return flow.Progress;
            if (v.kind == VariableKind.Subscribers) return Subscribers;
            int s = Slot(v);
            if (s < 0) return null;
            if (flow.vars != null && flow.vars.has[s]) return flow.vars.Get(s, v.type);
            if (flow.captured != null && flow.captured.has[s]) return flow.captured.Get(s, v.type);
            return shared.has[s] ? shared.Get(s, v.type) : null;
        }

        /// <summary>
        /// The value to show for a variable: its live value while in scope, otherwise the last value it
        /// had in this run. False when its declaration hasn't run yet (or nothing ran).
        /// </summary>
        public bool TryGetShownValue(VariableSymbol variable, out object value)
        {
            int s = Slot(variable);
            if (s < 0 || !_shown.has[s])
            {
                value = null;
                return false;
            }
            if (!TryGetSlot(variable, out value)) value = _shown.Get(s, variable.type);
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
            object[] result = new object[Program.outputs.Count];
            for (int i = 0; i < result.Length; i++) result[i] = Output(i);
            return result;
        }

        /// <summary>One out value by position.</summary>
        internal object Output(int i)
        {
            VariableSymbol v = Program.outputs[i];
            int s = Slot(v);
            return s >= 0 && shared.has[s] ? shared.Get(s, v.type) : RuntimeValues.Default(v.type);
        }

        /// <summary>The input values the current run was started with, by position.</summary>
        public IReadOnlyList<object> Inputs => _inputs;

        // ---- Frames -------------------------------------------------------------------------

        Slots StoreOf(Flow flow) => flow.vars ?? shared;

        Frame Enter(Flow flow, Frame f)
        {
            Slots store = StoreOf(flow);
            foreach (int s in f.slots) KeptOrDefault(store, s);
            return f;
        }

        /// <summary>The value a variable had when its block last ended in this run, else default(T).</summary>
        void KeptOrDefault(Slots store, int s)
        {
            if (_kept.has[s]) store.Take(s, _kept);
            else store.SetDefault(s, Program.slotSymbols[s].type);
        }

        internal void Leave(Flow flow)
        {
            Frame f = flow.Pop();
            // The main code's own variables (link rows too) stay while its forks may still run: the run's end parks them.
            if (flow == main && flow.IsFinished) return;
            Slots store = StoreOf(flow);
            foreach (int s in f.slots)
            {
                if (store.has[s]) _kept.Take(s, store);
                store.Drop(s);
            }
        }

        void PushBlock(Flow flow, BlockCode block) => flow.Push(Enter(flow, flow.BlockFrame(block)));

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
                        if (b.IsDone)
                        {
                            Leave(flow);
                            continue;
                        }
                        StatementCode c = b.code.code[b.index];
                        switch (c.kind)
                        {
                            case StatementKind.While:
                                b.index++;
                                flow.Push(flow.WhileFrame(c));
                                continue;
                            case StatementKind.For:
                                b.index++;
                                flow.Push(Enter(flow, flow.ForFrame(c)));
                                continue;
                            case StatementKind.Skip:
                                b.index++;
                                continue;
                        }
                        return;

                    case WhileFrame wf:
                        if (wf.phase == LoopPhase.Body)
                        {
                            wf.phase = LoopPhase.Condition;
                            continue;
                        }
                        return;

                    case ForFrame ff:
                        if (ff.phase == LoopPhase.Body)
                        {
                            ff.phase = ff.code.step != null ? LoopPhase.Step : LoopPhase.Condition;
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
                    StatementCode c = b.code.code[b.index];
                    b.index++;
                    if (c.kind == StatementKind.If) ExecuteIf(flow, c);
                    else c.run(this);
                    break;
                }

                case WhileFrame w:
                    if (w.code.condition(this))
                    {
                        w.phase = LoopPhase.Body;
                        PushBlock(flow, w.code.body);
                    }
                    else
                    {
                        Leave(flow);
                    }
                    break;

                case ForFrame f when f.code.collection != null:
                    ExecuteForIn(flow, f);
                    break;

                case ForFrame f:
                    switch (f.phase)
                    {
                        case LoopPhase.Initializer:
                            f.code.init.run(this);
                            f.phase = LoopPhase.Condition;
                            break;
                        case LoopPhase.Step:
                            f.code.step.run(this);
                            f.phase = LoopPhase.Condition;
                            break;
                        default:
                            if (f.code.condition == null || f.code.condition(this))
                            {
                                f.phase = LoopPhase.Body;
                                PushBlock(flow, f.code.body);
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
            StatementCode c = f.code;
            if (f.phase == LoopPhase.Initializer || !f.hasItems)
            {
                f.items ??= c.newItems();
                f.items.Take(c.collection(this));
                f.hasItems = true;
                f.position = f.phase != LoopPhase.Initializer ? f.items.After(c.readItem(this)) : 0;
                f.phase = LoopPhase.Condition;
                return;
            }
            if (f.position >= f.items.Count)
            {
                Leave(flow);
                return;
            }
            f.items.Write(this, f.position);
            f.position++;
            f.phase = LoopPhase.Body;
            PushBlock(flow, c.body);
        }

        /// <summary>Leaves the blocks of the innermost loop's body (their variables keep their last values), so the loop frame is on top.</summary>
        internal void LeaveToLoop(Flow flow, TextSpan at)
        {
            while (!flow.IsFinished && !(flow.Top is WhileFrame) && !(flow.Top is ForFrame)) Leave(flow);
            if (flow.IsFinished) throw new TinyRuntimeException(at, "'break' or 'continue' outside a loop");
        }

        /// <summary>The whole if / else if / else decision is one step; then the chosen block runs.</summary>
        void ExecuteIf(Flow flow, StatementCode c)
        {
            for (int i = 0; i < c.conditions.Length; i++)
            {
                if (c.conditions[i](this))
                {
                    PushBlock(flow, c.bodies[i]);
                    return;
                }
            }
            if (c.elseBody != null) PushBlock(flow, c.elseBody);
        }

        /// <summary>The values of the tuple assignment running now, read by its targets' <see cref="TupleItemExpression"/>s.</summary>
        internal object[] tupleValues;

        // ---- Values -------------------------------------------------------------------------

        internal static bool ValuesEqual(object l, object r)
        {
            if (l is float lf && r is float rf) return lf == rf; // NaN != NaN, like C#
            if (l is int li && r is int ri) return li == ri;
            if (l is TaskHandle || r is TaskHandle) return ReferenceEquals(l, r);
            return Equals(l, r);
        }

        /// <summary>int arithmetic like C# (unchecked: overflow wraps), but division by zero is a runtime error.</summary>
        internal static int IntArithmetic(BinaryOperator op, int a, int b, TextSpan span)
        {
            switch (op)
            {
                case BinaryOperator.Add: return unchecked(a + b);
                case BinaryOperator.Subtract: return unchecked(a - b);
                case BinaryOperator.Multiply: return unchecked(a * b);
                case BinaryOperator.Divide:
                    if (b == 0) throw new TinyRuntimeException(span, "Division by zero");
                    if (b == -1) return unchecked(-a); // int.MinValue / -1 would throw in C#
                    return a / b;
                case BinaryOperator.Modulo:
                    if (b == 0) throw new TinyRuntimeException(span, "Division by zero (in %)");
                    if (b == -1) return 0;
                    return a % b;
                case BinaryOperator.Power:
                    if (b < 0)
                    {
                        // 1 / a^|b|, truncated like int division.
                        if (a == 0) throw new TinyRuntimeException(span, "Division by zero (0 ^ negative)");
                        if (a == 1) return 1;
                        if (a == -1) return (b & 1) == 0 ? 1 : -1;
                        return 0;
                    }
                    int result = 1;
                    for (; b > 0; b >>= 1, a = unchecked(a * a))
                        if ((b & 1) == 1) result = unchecked(result * a);
                    return result;
                default:
                    throw new TinyRuntimeException(span, $"'{LanguageSchema.OperatorText(op)}' is not arithmetic");
            }
        }

        /// <summary>float arithmetic like C# (IEEE: x / 0 is infinity, 0 / 0 is NaN).</summary>
        internal static float FloatArithmetic(BinaryOperator op, float a, float b)
        {
            switch (op)
            {
                case BinaryOperator.Add: return a + b;
                case BinaryOperator.Subtract: return a - b;
                case BinaryOperator.Multiply: return a * b;
                case BinaryOperator.Divide: return a / b;
                case BinaryOperator.Power: return (float)Math.Pow(a, b);
                default: return a % b;
            }
        }
    }
}
