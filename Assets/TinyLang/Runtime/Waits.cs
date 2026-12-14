using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    /// <summary>Makes the wait of a registered wait function from its (already converted) arguments.</summary>
    public delegate TinyWait WaitStart(object[] args);

    /// <summary>What <see cref="Execution.Gate"/> allows when a wait wants to resume its script.</summary>
    public enum ResumeGate
    {
        /// <summary>The script resumes.</summary>
        Go,
        /// <summary>The script stays where it is until the host calls <see cref="Execution.Advance"/> again (ticking waits get no time meanwhile).</summary>
        Hold,
        /// <summary>The run stops.</summary>
        Stop,
    }

    /// <summary>
    /// What a flow is parked on. A script runs synchronously until it reaches a wait; the wait decides how
    /// the script is woken: it subscribes to an event (<see cref="IChanging"/>, a host callback...) or asks for
    /// ticks (<see cref="StartTicking"/>). <see cref="Complete"/> resumes the script at once, inside the
    /// call that completed it. Waits happen only between statements, so the pointer stays on the wait statement.
    /// </summary>
    public abstract class TinyWait
    {
        TinyTicker _ticker;
        bool _released, _beginning;
        internal Flow flow;

        /// <summary>The run whose flow waits.</summary>
        public Execution Run { get; private set; }
        /// <summary>The wait statement, or null for the yield of a run that used up its steps.</summary>
        public Statement Statement { get; internal set; }
        public CallExpression Call { get; internal set; }
        /// <summary>Completed: the flow moves on as soon as its run may resume.</summary>
        public bool IsOver { get; private set; }

        internal void Attach(Execution run, Flow waiting, Statement statement, CallExpression call)
        {
            Run = run;
            flow = waiting;
            Statement = statement;
            Call = call;
        }

        internal void Start()
        {
            _beginning = true;
            try
            {
                Begin();
            }
            finally
            {
                _beginning = false;
            }
        }

        /// <summary>The ticker <see cref="StartTicking"/> registers with: the run's <see cref="Execution.Ticker"/>.</summary>
        protected virtual TinyTicker Ticker => Run.Ticker;

        /// <summary>Starts waiting: subscribe to what ends the wait, or <see cref="StartTicking"/>. Completing here means no wait at all.</summary>
        protected internal abstract void Begin();

        /// <summary>Called once when the wait is left: over, or abandoned (a stop, an error, a moved pointer). Unsubscribe here.</summary>
        protected virtual void End() { }

        /// <summary>One tick of a ticking wait (scaled seconds).</summary>
        protected internal virtual void Tick(float deltaTime) { }

        /// <summary>The ⏭ on a paused run: by default the wait ends.</summary>
        protected internal virtual void Step() => Complete();

        /// <summary>A change-driven wait checks itself again (a variable it reads was written, a task ended).</summary>
        internal virtual void Recheck(bool tasksChanged) { }

        internal virtual void Written(VariableSymbol variable) { }

        /// <summary>0..1 where it can be measured, otherwise 0.</summary>
        public virtual float Progress => 0;

        /// <summary>Text for the Inspector's value column.</summary>
        public virtual string Text => "";

        /// <summary>The wait in a task's status: "wait Seconds 0.4/1.5 s".</summary>
        public virtual string Describe() => Call == null ? "yield" : "wait " + Call.Function.name + "…";

        /// <summary>Asks for a <see cref="Tick"/> on every tick of <see cref="Ticker"/>, until the wait is over.</summary>
        protected void StartTicking()
        {
            if (_ticker != null || _released) return;
            _ticker = Ticker;
            _ticker.Add(this);
        }

        internal TinyTicker RegisteredTicker => _ticker;

        /// <summary>The wait is over: the script resumes now (or when the run may resume: unpaused, its owner active).</summary>
        protected void Complete()
        {
            if (IsOver || _released) return;
            IsOver = true;
            TinyTicker ticker = _ticker;
            _ticker?.Remove(this);
            _ticker = null;
            Run.WaitOver(ticker);
        }

        /// <summary>The progress changed: the wait statement runs again with it (float p = wait Seconds(2)).</summary>
        protected void Report()
        {
            if (!IsOver && !_released) Run.WaitProgressed(this);
        }

        /// <summary>The run fails with this message, at the wait.</summary>
        protected void Fail(string message) => Fail(new TinyRuntimeException(Span, message));

        internal TextSpan Span => Call != null ? Call.Name.Span : Statement != null ? Statement.Span : new(0, 0, 1, 1);

        internal void Fail(Exception e)
        {
            if (_released) return;
            if (_beginning) throw e is TinyRuntimeException ? e : new TinyRuntimeException(Span, e.Message);
            Run.WaitFailed(e, Span);
        }

        internal void Release()
        {
            if (_released) return;
            _released = true;
            _ticker?.Remove(this);
            _ticker = null;
            End();
        }

        internal void TickSafe(float deltaTime)
        {
            try
            {
                Tick(deltaTime);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }
    }

    /// <summary>
    /// Holds the waits that need ticks (Seconds, a polled 'wait until', C# coroutines), not the scripts:
    /// a script that waits for an event costs nothing here. The host calls <see cref="Tick"/> once per
    /// frame. Waits of a paused or held run get no time.
    /// </summary>
    public sealed class TinyTicker
    {
        readonly List<TinyWait> _waits = new();
        readonly List<Execution> _deferred = new();
        bool _ticking;

        public int Count => _waits.Count;

        internal void Add(TinyWait w) => _waits.Add(w);
        internal void Remove(TinyWait w) => _waits.Remove(w);

        /// <summary>While ticking, the runs resume after every wait got its time (so one tick's order doesn't depend on registration).</summary>
        internal bool Defer(Execution run)
        {
            if (!_ticking) return false;
            if (!_deferred.Contains(run)) _deferred.Add(run);
            return true;
        }

        public void Tick(float deltaTime)
        {
            if (_ticking) return;
            TinyWait[] round = _waits.ToArray();
            _ticking = true;
            try
            {
                foreach (TinyWait w in round)
                    if (w.RegisteredTicker == this && w.Run.MayTick()) w.TickSafe(deltaTime);
            }
            finally
            {
                _ticking = false;
            }
            Execution[] runs = _deferred.ToArray();
            _deferred.Clear();
            foreach (Execution run in runs) run.Advance();
        }
    }

    /// <summary>wait Seconds(t): scaled time from the ticker, frozen while the run is paused or held.</summary>
    public class SecondsWait : TinyWait
    {
        public float Duration { get; }
        public float Elapsed { get; internal set; }

        public SecondsWait(float seconds)
        {
            Duration = seconds;
        }

        protected internal override void Begin()
        {
            if (Duration > 0) StartTicking();
            else Complete(); // 0, negative or NaN: no wait
        }

        protected internal override void Tick(float deltaTime)
        {
            if (deltaTime > 0) Elapsed += deltaTime;
            if (Elapsed >= Duration) Complete();
            else Report();
        }

        protected internal override void Step()
        {
            Elapsed = Math.Min(Duration, Elapsed + Execution.stepSeconds);
            if (Elapsed >= Duration) Complete();
            else Report();
        }

        /// <summary>The time left. Settable while paused (the Inspector's draggable bar).</summary>
        public float Remaining
        {
            get => Math.Max(0, Duration - Elapsed);
            set => Elapsed = Math.Max(0, Math.Min(Duration, Duration - value));
        }

        public override float Progress => Duration > 0 ? Math.Min(1, Elapsed / Duration) : 1;
        public override string Text => Elapsed.ToString("0.0", CultureInfo.InvariantCulture) + " / " + ValueText.Float(Duration) + " s";
        public override string Describe() => "wait Seconds " + Elapsed.ToString("0.0", CultureInfo.InvariantCulture) + "/" + ValueText.Float(Duration) + " s";
    }

    /// <summary>Over at the next tick: Unity's wait Frame(), and the yield of a run that used up its steps.</summary>
    public class NextTickWait : TinyWait
    {
        protected internal override void Begin() => StartTicking();
        protected internal override void Tick(float deltaTime) => Complete();
        public override string Describe() => Call == null ? "yield" : "wait " + Call.Function.name;
    }

    /// <summary>
    /// wait until c. Without ticking when every part of c is a script variable, an <see cref="IChanging"/>
    /// object (its members and conversions too), a task, a literal or an operator on values: c is checked
    /// again when one of them changes. Anything else (a global, a function, a member of another object, a
    /// collection) can't tell when it changes, so c is also checked on every tick.
    /// </summary>
    sealed class UntilWait : TinyWait
    {
        readonly List<VariableSymbol> _vars = new();
        readonly List<VariableSymbol> _sourceVars = new();
        readonly List<IChanging> _sources = new();
        CallExpression _analyzed;
        bool _tasks, _poll, _dirty;

        /// <summary>The condition's value at the last check.</summary>
        public bool LastCondition { get; private set; }

        Expression Condition => Call.Arguments[0];

        protected internal override void Begin()
        {
            LastCondition = Run.EvaluateBoolIn(flow, Condition);
            if (LastCondition)
            {
                Complete();
                return;
            }
            Run.watchers.Add(this);
            Listen();
        }

        void Listen()
        {
            if (_analyzed != Call)
            {
                _analyzed = Call;
                _vars.Clear();
                _sourceVars.Clear();
                _tasks = _poll = false;
                Walk(Condition);
                if (_poll) StartTicking();
            }
            Unsubscribe();
            foreach (VariableSymbol v in _sourceVars)
                if (Run.ReadIn(flow, v) is IChanging c)
                {
                    c.OnChanged += Changed;
                    _sources.Add(c);
                }
        }

        void Unsubscribe()
        {
            foreach (IChanging c in _sources) c.OnChanged -= Changed;
            _sources.Clear();
        }

        void Changed()
        {
            if (Run.IsAdvancing) _dirty = true;
            else Check();
        }

        internal override void Written(VariableSymbol variable)
        {
            if (_vars.Contains(variable)) _dirty = true;
        }

        internal override void Recheck(bool tasksChanged)
        {
            if (!_dirty && !(_tasks && tasksChanged)) return;
            _dirty = false;
            Check();
        }

        protected internal override void Tick(float deltaTime) => Check();

        void Check()
        {
            if (IsOver) return;
            bool value;
            try
            {
                value = Run.EvaluateBoolIn(flow, Condition);
            }
            catch (Exception e)
            {
                Fail(e);
                return;
            }
            LastCondition = value;
            if (value) Complete();
            else Listen();
        }

        protected override void End()
        {
            Unsubscribe();
            Run.watchers.Remove(this);
        }

        void Walk(Expression e)
        {
            if (e == null) return;
            if (e.ConvertedType != null && e.Type != null && e.ConvertedType != e.Type && e.Type.kind == TypeKind.Reference && !e.Type.isChanging)
                _poll = true; // a host conversion that reads an object nobody hears change
            switch (e)
            {
                case LiteralExpression _:
                    return;
                case NameExpression n:
                    if (n.Variable != null) Read(n.Variable);
                    else if (n.Global != null) _poll = true;
                    return;
                case CallExpression c:
                    if (c.Function != null)
                    {
                        if (c.Function.isIntrinsic && !c.IsMethod) _tasks = true; // IsRunning, Progress
                        else if (!c.IsMethod || !Pure(c.Arguments[0].Type)) _poll = true;
                    }
                    foreach (Expression a in c.Arguments) Walk(a);
                    return;
                case MemberExpression m:
                    if (!Pure(m.Object.Type)) _poll = true;
                    Walk(m.Object);
                    return;
                case UnaryExpression u:
                    Walk(u.Operand);
                    return;
                case BinaryExpression b:
                    Walk(b.Left);
                    Walk(b.Right);
                    return;
                case ConditionalExpression c:
                    Walk(c.Condition);
                    Walk(c.WhenTrue);
                    Walk(c.WhenFalse);
                    return;
                case VectorExpression v:
                    foreach (Expression x in v.Elements) Walk(x);
                    return;
                case PairExpression p:
                    Walk(p.Key);
                    Walk(p.Value);
                    return;
                case CollectionExpression col:
                    foreach (Expression x in col.Elements) Walk(x);
                    if (col.Keys != null)
                        foreach (Expression x in col.Keys) Walk(x);
                    return;
                default:
                    _poll = true;
                    return;
            }
        }

        void Read(VariableSymbol v)
        {
            if (!_vars.Contains(v)) _vars.Add(v);
            if (v.type.isChanging)
            {
                if (!_sourceVars.Contains(v)) _sourceVars.Add(v);
            }
            else if (v.type.kind == TypeKind.Task) _tasks = true;
            else if (v.type.IsCollection) _poll = true;
        }

        static bool Pure(TinyType t) =>
            t != null && (t.isChanging || t.kind is TypeKind.Bool or TypeKind.Int or TypeKind.Float or TypeKind.String or TypeKind.Value or TypeKind.Enum or TypeKind.Pair);

        public override string Text => LastCondition ? "true" : "false";
        public override string Describe() => "wait until " + Text;
    }

    /// <summary>
    /// wait until change x / change all a, b / change any a, b. An <see cref="IChanging"/> object changes at its
    /// OnChanged, without ticking; any other value is read again on every tick and has changed when it differs
    /// from its value at the start (a collection by its items). all: each has changed at least once.
    /// </summary>
    sealed class ChangeWait(bool all, object[] values) : TinyWait
    {
        readonly List<(IChanging source, Action changed)> _sources = new();
        object[] _start;
        bool[] _changed;

        protected internal override void Begin()
        {
            _changed = new bool[values.Length];
            _start = new object[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] is IChanging c)
                {
                    int index = i;
                    Action changed = () => Changed(index);
                    c.OnChanged += changed;
                    _sources.Add((c, changed));
                }
                else
                {
                    _start[i] = Snapshot(values[i]);
                    StartTicking();
                }
            }
        }

        protected internal override void Tick(float deltaTime)
        {
            try
            {
                for (int i = 0; i < values.Length; i++)
                    if (values[i] is not IChanging && !Same(_start[i], Snapshot(Run.EvaluateIn(flow, Call.Arguments[i]))))
                        _changed[i] = true;
            }
            catch (Exception e)
            {
                Fail(e);
                return;
            }
            Check();
        }

        void Changed(int index)
        {
            _changed[index] = true;
            Check();
        }

        void Check()
        {
            if (all ? Array.TrueForAll(_changed, c => c) : Array.Exists(_changed, c => c)) Complete();
        }

        static object Snapshot(object value)
        {
            if (value is not ITinyCollection) return value;
            var items = new List<object>();
            foreach (object item in (IEnumerable)value) items.Add(item);
            return items;
        }

        static bool Same(object a, object b) =>
            a is List<object> x && b is List<object> y ? x.SequenceEqual(y) : Equals(a, b);

        protected override void End()
        {
            foreach ((IChanging source, Action changed) in _sources) source.OnChanged -= changed;
            _sources.Clear();
        }

        public override string Describe() => "wait until " + Call.Function.name;
    }

    /// <summary>wait all / wait any: checked again whenever a task of the run ends.</summary>
    sealed class JoinWait(bool all, object[] tasks) : TinyWait
    {
        protected internal override void Begin()
        {
            if (Done) Complete();
            else Run.watchers.Add(this);
        }

        internal override void Recheck(bool tasksChanged)
        {
            if (tasksChanged && Done) Complete();
        }

        protected internal override void Step()
        {
            if (Done) Complete();
        }

        protected override void End() => Run.watchers.Remove(this);

        bool Done
        {
            get
            {
                bool allDone = true, anyDone = false;
                foreach (object t in tasks)
                {
                    bool done = !(t is TaskHandle h) || !h.IsRunning;
                    allDone &= done;
                    anyDone |= done;
                }
                return all ? allDone : anyDone || tasks.Length == 0;
            }
        }

        /// <summary>all: the average of its tasks (2 done + 1 half done = 5/6); any: the maximum.</summary>
        public override float Progress
        {
            get
            {
                if (tasks.Length == 0) return 1;
                float sum = 0, max = 0;
                foreach (object t in tasks)
                {
                    float p = t is TaskHandle h ? (h.IsRunning ? h.Progress : 1) : 1;
                    sum += p;
                    if (p > max) max = p;
                }
                return all ? sum / tasks.Length : max;
            }
        }

        public override string Text
        {
            get
            {
                int done = 0;
                foreach (object t in tasks)
                    if (!(t is TaskHandle h) || !h.IsRunning) done++;
                return done + "/" + tasks.Length + " done";
            }
        }

        public override string Describe() => all ? "wait all" : "wait any";
    }

    /// <summary>
    /// A C# coroutine registered with AddCoroutine, run like Unity does on every tick: "yield return null"
    /// (or anything unknown) waits one tick, a number waits that many scaled seconds, a nested IEnumerator
    /// runs right away and the parent continues when it ends.
    /// </summary>
    public sealed class CoroutineWait : TinyWait
    {
        readonly Stack<IEnumerator> _stack = new();
        float _delay;

        /// <summary>The coroutine's own progress report (yield return a <see cref="ProgressReport"/>), 0 until it reports.</summary>
        public float ReportedProgress { get; private set; }

        internal CoroutineWait(IEnumerator routine)
        {
            if (routine != null) _stack.Push(routine);
        }

        protected internal override void Begin()
        {
            if (Advance(0)) Complete();
            else StartTicking();
        }

        protected internal override void Tick(float deltaTime)
        {
            if (Advance(deltaTime)) Complete();
            else Report();
        }

        protected internal override void Step()
        {
            if (_delay > Execution.stepSeconds)
            {
                _delay -= Execution.stepSeconds;
                Report();
                return;
            }
            _delay = 0;
            if (Advance(0)) Complete();
            else Report();
        }

        /// <summary>Disposes a coroutine that hasn't finished, so its finally blocks run (unsubscribing, for example).</summary>
        protected override void End()
        {
            while (_stack.Count > 0) (_stack.Pop() as IDisposable)?.Dispose();
        }

        /// <summary>Runs the coroutine until its next yield. True when it is finished.</summary>
        bool Advance(float deltaTime)
        {
            if (_delay > 0)
            {
                _delay -= deltaTime;
                if (_delay > 0) return false;
            }
            for (int guard = 0; guard < 100_000; guard++)
            {
                if (_stack.Count == 0) return true;
                IEnumerator top = _stack.Peek();
                bool moved;
                try
                {
                    moved = top.MoveNext();
                }
                catch (Exception ex)
                {
                    throw new TinyRuntimeException(Span, $"'{Call.Function.name}' failed: {ex.GetType().Name}: {ex.Message}");
                }
                if (!moved)
                {
                    _stack.Pop();
                    continue;
                }
                switch (top.Current)
                {
                    case ProgressReport report:
                        ReportedProgress = report.value; // not a wait: the coroutine goes on in the same tick
                        continue;
                    case IEnumerator nested:
                        _stack.Push(nested);
                        continue;
                    case float f:
                        _delay = f;
                        return false;
                    case int i:
                        _delay = i;
                        return false;
                    case double d:
                        _delay = (float)d;
                        return false;
                    default:
                        return false;
                }
            }
            throw new TinyRuntimeException(Span, $"'{Call.Function.name}' never yields");
        }

        public override float Progress => ReportedProgress;
        public override string Text => Call.Function.name + "…";
    }

    /// <summary>A wait function that gets a resume callback (AddWait with an Action last): over when the host calls it. A late call, after the run stopped, does nothing.</summary>
    sealed class ResumeWait(Action<Action> start) : TinyWait
    {
        protected internal override void Begin() => start(Complete);
    }

    public sealed partial class Execution
    {
        /// <summary>How much time one ⏭ gives a waiting flow (scaled seconds).</summary>
        public const float stepSeconds = 0.1f;

        /// <summary>The ticker this run's ticking waits register with: its own, unless the host shares one (Unity's TinyRunner).</summary>
        public TinyTicker Ticker { get; set; } = new();

        /// <summary>
        /// Asked before a wait resumes the script and before a ticking wait gets time: the host's owner
        /// check (Unity: a destroyed owner stops the run, a disabled one holds it). Null: always Go.
        /// </summary>
        public Func<ResumeGate> Gate { get; set; }

        /// <summary>The change-driven waits (until, all, any) checked inside the run.</summary>
        internal readonly List<TinyWait> watchers = new();
        bool _tasksChanged;

        internal void TasksChanged() => _tasksChanged = true;

        /// <summary>
        /// Starts the wait of a wait statement. A wait that is over at once (wait Seconds(0), a true
        /// 'wait until', a coroutine that ends before its first yield, finished tasks) doesn't wait at all.
        /// </summary>
        void BeginWait(Flow flow, Statement statement, CallExpression call)
        {
            FunctionSymbol fn = call.Function;
            TinyWait wait;
            if (fn.isIntrinsic && fn.name == "until") wait = new UntilWait();
            else
            {
                object[] args = new object[call.Arguments.Count];
                for (int i = 0; i < args.Length; i++) args[i] = Evaluate(call.Arguments[i]);
                wait = MakeWait(fn, args, call);
            }
            wait.Attach(this, flow, statement, call);
            flow.Wait = wait;
            wait.Start();
            if (wait.IsOver) flow.Wait = null;
        }

        static TinyWait MakeWait(FunctionSymbol fn, object[] args, CallExpression call)
        {
            try
            {
                switch (fn.hostData)
                {
                    case WaitStart start:
                        return start(args) ?? throw new TinyRuntimeException(call.Name.Span, $"'{fn.name}' gave no wait");
                    case HostFunction routine when fn.kind == FunctionKind.Coroutine:
                        return new CoroutineWait(routine(args) as IEnumerator);
                }
            }
            catch (TinyRuntimeException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new TinyRuntimeException(call.Name.Span, $"'{fn.name}' failed: {ex.GetType().Name}: {ex.Message}");
            }
            if (fn.isIntrinsic)
                switch (fn.name)
                {
                    case "Seconds":
                        return new SecondsWait((float)args[0]);
                    case Parser.changeAll:
                    case Parser.changeAny:
                        return new ChangeWait(fn.name == Parser.changeAll, args);
                    case "all":
                    case "any":
                        // all / any of a List<task>: the tasks the list holds when the wait starts.
                        object[] tasks = args.Length == 1 && args[0] is List<TaskHandle> list ? list.ToArray() : args;
                        return new JoinWait(fn.name == "all", tasks);
                }
            throw new TinyRuntimeException(call.Name.Span, $"'{fn.name}' has no implementation in this language");
        }

        /// <summary>A wait is over: the run resumes now, or after the tick that completed it.</summary>
        internal void WaitOver(TinyTicker from)
        {
            if (from != null && from.Defer(this)) return;
            Advance();
        }

        /// <summary>A wait's progress changed: its statement runs again with it.</summary>
        internal void WaitProgressed(TinyWait w)
        {
            if (_advancing || Status != ExecutionStatus.Running || w.Statement?.WaitCall == null || w.flow.Wait != w) return;
            Flow saved = _currentFlow;
            Current = w.flow;
            try
            {
                RunWaitStatement(w.Statement);
            }
            catch (Exception e)
            {
                Fail(e, w.Statement.Span);
            }
            finally
            {
                _currentFlow = saved;
            }
            ReportProgress();
            if (!(w.RegisteredTicker?.Defer(this) ?? false)) Advance();
        }

        internal void WaitFailed(Exception e, TextSpan at)
        {
            if (Status != ExecutionStatus.Running) return;
            Fail(e, at);
            RaiseEnded();
        }

        /// <summary>True while the run executes statements: a change heard now is checked after the statement.</summary>
        internal bool IsAdvancing => _advancing;

        /// <summary>Ticking waits get time only while the run goes: not paused, and its gate lets it.</summary>
        internal bool MayTick() => Status == ExecutionStatus.Running && !IsPaused && MayResume();

        bool MayResume()
        {
            if (Gate == null) return true;
            switch (Gate())
            {
                case ResumeGate.Go:
                    return true;
                case ResumeGate.Stop:
                    Stop();
                    return false;
                default:
                    return false;
            }
        }

        internal bool EvaluateBoolIn(Flow flow, Expression e)
        {
            Flow saved = _currentFlow;
            Current = flow;
            try
            {
                return EvaluateBool(e);
            }
            finally
            {
                _currentFlow = saved;
            }
        }

        internal object EvaluateIn(Flow flow, Expression e)
        {
            Flow saved = _currentFlow;
            Current = flow;
            try
            {
                return Evaluate(e);
            }
            finally
            {
                _currentFlow = saved;
            }
        }

        internal object ReadIn(Flow flow, VariableSymbol v)
        {
            Flow saved = _currentFlow;
            Current = flow;
            try
            {
                return TryRead(v, out object value) ? value : null;
            }
            finally
            {
                _currentFlow = saved;
            }
        }

        /// <summary>Moves every flow whose wait is over past its wait statement. True when one did.</summary>
        bool FinishOverWaits()
        {
            bool any = false;
            foreach (Flow flow in Flows())
            {
                if (Status != ExecutionStatus.Running) break;
                TinyWait w = flow.Wait;
                if (w == null || !w.IsOver) continue;
                any = true;
                flow.Wait = null;
                Current = flow;
                try
                {
                    if (w.Statement?.WaitCall != null) RunWaitStatement(w.Statement);
                    Settle(flow);
                }
                catch (Exception e)
                {
                    Fail(e, w.Span);
                }
                finally
                {
                    Current = main;
                }
            }
            return any;
        }

        /// <summary>Lets the change-driven waits check themselves. True when one is newly over.</summary>
        bool RecheckWatchers()
        {
            bool tasks = _tasksChanged;
            _tasksChanged = false;
            bool over = false;
            foreach (TinyWait w in watchers.ToArray())
            {
                if (w.IsOver || Status != ExecutionStatus.Running) continue;
                w.Recheck(tasks);
                over |= w.IsOver;
            }
            return over;
        }

        /// <summary>A run that used up its steps without waiting yields to the next tick instead of freezing.</summary>
        void YieldFlows()
        {
            foreach (Flow flow in Flows())
            {
                if (!CanRun(flow)) continue;
                NextTickWait w = new();
                w.Attach(this, flow, null, null);
                flow.Wait = w;
                w.Start();
            }
        }

        void NotifyWritten(VariableSymbol v)
        {
            foreach (TinyWait w in watchers) w.Written(v);
        }
    }
}

namespace Tiny.Runtime
{
    /// <summary>
    /// Yielded by a registered C# coroutine to report how far it is (0..1): the task's progress and the
    /// Inspector's bar use it. It doesn't wait: the coroutine continues right away.
    /// <code>yield return ProgressReport.Of(i / (float)count);</code>
    /// </summary>
    public sealed class ProgressReport
    {
        public readonly float value;

        ProgressReport(float value) => this.value = value;

        public static ProgressReport Of(float progress) => new(float.IsNaN(progress) ? 0 :
            progress < 0 ? 0 :
            progress > 1 ? 1 : progress);
    }
}
