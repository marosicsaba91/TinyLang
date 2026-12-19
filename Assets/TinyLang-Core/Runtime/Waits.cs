using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Tiny.Compiler;

namespace Tiny.Runtime
{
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
    /// The core's waits are made once per wait site of a run and started again each time.
    /// </summary>
    public abstract class TinyWait
    {
        TinyTicker _ticker;
        bool _released, _beginning;
        internal Flow flow;
        internal WaitSite site;

        /// <summary>The run whose flow waits.</summary>
        public Execution Run { get; private set; }
        /// <summary>The wait statement, or null for the yield of a run that used up its steps.</summary>
        public Statement Statement { get; internal set; }
        public CallExpression Call { get; internal set; }
        /// <summary>Completed: the flow moves on as soon as its run may resume.</summary>
        public bool IsOver { get; private set; }

        internal void Attach(Execution run, Flow waiting, WaitSite at)
        {
            Run = run;
            flow = waiting;
            site = at;
            Statement = at?.statement;
            Call = at?.call;
            IsOver = false;
            _released = false;
            _ticker = null;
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

        /// <summary>The wait in a task's status: "wait seconds 0.4/1.5 s".</summary>
        public virtual string Describe() => Call == null ? "yield" : "wait " + Call.function.name + "…";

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

        /// <summary>The progress changed: the wait statement runs again with it (float p = wait seconds 2).</summary>
        protected void Report()
        {
            if (!IsOver && !_released) Run.WaitProgressed(this);
        }

        /// <summary>The run fails with this message, at the wait.</summary>
        protected void Fail(string message) => Fail(new TinyRuntimeException(Span, message));

        internal TextSpan Span => Call != null ? Call.name.span : Statement != null ? Statement.span : new(0, 0, 1, 1);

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
        readonly List<TinyWait> _round = new();
        readonly List<Execution> _deferred = new();
        readonly List<Execution> _resuming = new();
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
            _round.Clear();
            _round.AddRange(_waits);
            _ticking = true;
            try
            {
                foreach (TinyWait w in _round)
                    if (w.RegisteredTicker == this && w.Run.MayTick()) w.TickSafe(deltaTime);
            }
            finally
            {
                _ticking = false;
                _round.Clear();
            }
            _resuming.Clear();
            _resuming.AddRange(_deferred);
            _deferred.Clear();
            foreach (Execution run in _resuming) run.Advance();
            _resuming.Clear();
        }
    }

    /// <summary>wait seconds t: scaled time from the ticker, frozen while the run is paused or held.</summary>
    public class SecondsWait : TinyWait
    {
        public float Duration { get; private set; }
        public float Elapsed { get; internal set; }

        public SecondsWait(float seconds)
        {
            Duration = seconds;
        }

        /// <summary>Starts it over for another wait of <paramref name="seconds"/> (a wait made once and reused).</summary>
        public void Restart(float seconds)
        {
            Duration = seconds;
            Elapsed = 0;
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
        public override string Describe() => "wait seconds " + Elapsed.ToString("0.0", CultureInfo.InvariantCulture) + "/" + ValueText.Float(Duration) + " s";
    }

    /// <summary>Over at the next tick: wait Frame(), and the yield of a run that used up its steps.</summary>
    public class NextTickWait : TinyWait
    {
        protected internal override void Begin() => StartTicking();
        protected internal override void Tick(float deltaTime) => Complete();
        public override string Describe() => Call == null ? "yield" : "wait " + Call.function.name;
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
        readonly Action _changed;
        CallExpression _analyzed;
        bool _tasks, _poll, _dirty;

        public UntilWait() => _changed = Changed;

        /// <summary>The condition's value at the last check.</summary>
        public bool LastCondition { get; private set; }

        protected internal override void Begin()
        {
            _dirty = false;
            LastCondition = Run.EvaluateIn(flow, site.condition);
            if (LastCondition)
            {
                Complete();
                return;
            }
            Run.watchers.Add(this);
            Listen(true);
        }

        void Listen(bool begin)
        {
            if (_analyzed != Call)
            {
                _analyzed = Call;
                _vars.Clear();
                _sourceVars.Clear();
                _tasks = _poll = false;
                Walk(Call.arguments[0]);
            }
            if (begin && _poll) StartTicking();
            Unsubscribe();
            foreach (VariableSymbol v in _sourceVars)
                if (Run.ReadIn(flow, v) is IChanging c)
                {
                    c.OnChanged += _changed;
                    _sources.Add(c);
                }
        }

        void Unsubscribe()
        {
            foreach (IChanging c in _sources) c.OnChanged -= _changed;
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
                value = Run.EvaluateIn(flow, site.condition);
            }
            catch (Exception e)
            {
                Fail(e);
                return;
            }
            LastCondition = value;
            if (value) Complete();
            else Listen(false);
        }

        protected override void End()
        {
            Unsubscribe();
            Run.watchers.Remove(this);
        }

        void Walk(Expression e)
        {
            if (e == null) return;
            if (e.convertedType != null && e.type != null && e.convertedType != e.type && e.type.kind == TypeKind.Reference && !e.type.isChanging)
                _poll = true; // a host conversion that reads an object nobody hears change
            switch (e)
            {
                case LiteralExpression _:
                    return;
                case NameExpression n:
                    if (n.variable != null) Read(n.variable);
                    else if (n.global != null) _poll = true;
                    return;
                case CallExpression c:
                    if (c.function != null)
                    {
                        if (c.function.isIntrinsic && !c.isMethod) _tasks = true; // IsRunning, Progress
                        else if (!c.isMethod || !Pure(c.arguments[0].type)) _poll = true;
                    }
                    foreach (Expression a in c.arguments) Walk(a);
                    return;
                case MemberExpression m:
                    if (!Pure(m.@object.type)) _poll = true;
                    Walk(m.@object);
                    return;
                case UnaryExpression u:
                    Walk(u.operand);
                    return;
                case BinaryExpression b:
                    Walk(b.left);
                    Walk(b.right);
                    return;
                case ConditionalExpression c:
                    Walk(c.condition);
                    Walk(c.whenTrue);
                    Walk(c.whenFalse);
                    return;
                case VectorExpression v:
                    foreach (Expression x in v.elements) Walk(x);
                    return;
                case PairExpression p:
                    Walk(p.key);
                    Walk(p.value);
                    return;
                case CollectionExpression col:
                    foreach (Expression x in col.elements) Walk(x);
                    if (col.keys != null)
                        foreach (Expression x in col.keys) Walk(x);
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
    /// OnChanged, without ticking, and so does a collection of them (states: at the change of any of its items); any
    /// other value is read again on every tick and has changed when it differs from its value at the start (a collection by its items).
    /// all: each has changed at least once.
    /// </summary>
    sealed class ChangeWait : TinyWait
    {
        readonly List<(IChanging source, Action handler)> _sources = new();
        object[] _values, _start;
        bool[] _changed;
        Action[] _handlers;
        bool _all;

        internal void Restart(bool all, int count)
        {
            _all = all;
            if (_values != null && _values.Length == count) return;
            _values = new object[count];
            _start = new object[count];
            _changed = new bool[count];
            _handlers = new Action[count];
            for (int i = 0; i < count; i++)
            {
                int index = i;
                _handlers[i] = () => Changed(index);
            }
        }

        internal object[] Values => _values;

        protected internal override void Begin()
        {
            Array.Clear(_changed, 0, _changed.Length);
            for (int i = 0; i < _values.Length; i++)
            {
                if (_values[i] is IChanging c) Listen(c, i);
                else if (IsChangingCollection(_values[i]))
                {
                    foreach (object item in (IEnumerable)_values[i])
                        if (item is IChanging each) Listen(each, i);
                }
                else
                {
                    _start[i] = Snapshot(_values[i]);
                    StartTicking();
                }
            }
        }

        void Listen(IChanging source, int index)
        {
            source.OnChanged += _handlers[index];
            _sources.Add((source, _handlers[index]));
            _start[index] = null;
        }

        /// <summary>A collection of IChanging objects (link list&lt;state&lt;bool&gt;&gt;): it changes when any of them does.</summary>
        static bool IsChangingCollection(object value)
        {
            if (value is not IEnumerable items || value is string) return false;
            foreach (object item in items)
                if (item is IChanging) return true;
            return false;
        }

        protected internal override void Tick(float deltaTime)
        {
            try
            {
                for (int i = 0; i < _values.Length; i++)
                    if (_values[i] is not IChanging && !IsChangingCollection(_values[i]) && !Same(_start[i], Snapshot(Run.EvaluateIn(flow, site.args[i]))))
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
            if (_all ? Array.TrueForAll(_changed, c => c) : Array.Exists(_changed, c => c)) Complete();
        }

        static object Snapshot(object value)
        {
            if (value is not ITinyCollection) return value;
            List<object> items = new();
            foreach (object item in (IEnumerable)value) items.Add(item);
            return items;
        }

        static bool Same(object a, object b) =>
            a is List<object> x && b is List<object> y ? x.SequenceEqual(y) : Equals(a, b);

        protected override void End()
        {
            foreach ((IChanging source, Action handler) in _sources) source.OnChanged -= handler;
            _sources.Clear();
        }

        public override string Describe() => "wait until " + Call.function.name;
    }

    /// <summary>wait all / wait any: checked again whenever a task of the run ends.</summary>
    sealed class JoinWait : TinyWait
    {
        internal readonly List<object> tasks = new();
        internal bool all;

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
                return all ? allDone : anyDone || tasks.Count == 0;
            }
        }

        /// <summary>all: the average of its tasks (2 done + 1 half done = 5/6); any: the maximum.</summary>
        public override float Progress
        {
            get
            {
                if (tasks.Count == 0) return 1;
                float sum = 0, max = 0;
                foreach (object t in tasks)
                {
                    float p = t is TaskHandle h ? (h.IsRunning ? h.Progress : 1) : 1;
                    sum += p;
                    if (p > max) max = p;
                }
                return all ? sum / tasks.Count : max;
            }
        }

        public override string Text
        {
            get
            {
                int done = 0;
                foreach (object t in tasks)
                    if (!(t is TaskHandle h) || !h.IsRunning) done++;
                return done + "/" + tasks.Count + " done";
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

        internal void Restart(IEnumerator routine)
        {
            _stack.Clear();
            _delay = 0;
            ReportedProgress = 0;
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
                    throw new TinyRuntimeException(Span, $"'{Call.function.name}' failed: {ex.GetType().Name}: {ex.Message}");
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
            throw new TinyRuntimeException(Span, $"'{Call.function.name}' never yields");
        }

        public override float Progress => ReportedProgress;
        public override string Text => Call.function.name + "…";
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
        readonly List<TinyWait> _rechecking = new();
        bool _tasksChanged;
        /// <summary>The wait object of each wait site, reused each time the site waits.</summary>
        TinyWait[] _waitObjects;

        internal void TasksChanged() => _tasksChanged = true;

        /// <summary>
        /// Starts the wait of a wait statement. A wait that is over at once (wait seconds 0, a true
        /// 'wait until', a coroutine that ends before its first yield, finished tasks) doesn't wait at all.
        /// </summary>
        internal void BeginWait(WaitSite site)
        {
            Flow flow = Current;
            TinyWait wait = MakeWait(site);
            wait.Attach(this, flow, site);
            flow.Wait = wait;
            wait.Start();
            if (wait.IsOver) flow.Wait = null;
        }

        TinyWait MakeWait(WaitSite site)
        {
            ref TinyWait reused = ref _waitObjects[site.id];
            switch (site.kind)
            {
                case WaitKind.Until:
                    return reused ??= new UntilWait();
                case WaitKind.Seconds:
                {
                    SecondsWait w = (SecondsWait)(reused ??= new SecondsWait(0));
                    w.Restart(site.seconds(this));
                    return w;
                }
                case WaitKind.Change:
                {
                    ChangeWait w = (ChangeWait)(reused ??= new ChangeWait());
                    w.Restart(site.call.function.name == Parser.changeAll, site.args.Length);
                    for (int i = 0; i < site.args.Length; i++) w.Values[i] = site.args[i](this);
                    return w;
                }
                case WaitKind.Join:
                {
                    JoinWait w = (JoinWait)(reused ??= new JoinWait());
                    w.all = site.call.function.name == "all";
                    w.tasks.Clear();
                    // all / any of a List<task>: the tasks the list holds when the wait starts.
                    if (site.args.Length == 1 && site.args[0](this) is List<TaskHandle> list)
                        foreach (TaskHandle t in list) w.tasks.Add(t);
                    else
                        foreach (Func<Execution, object> arg in site.args) w.tasks.Add(arg(this));
                    return w;
                }
                case WaitKind.Routine:
                {
                    CoroutineWait w = (CoroutineWait)(reused ??= new CoroutineWait());
                    w.Restart(site.routine(this));
                    return w;
                }
                case WaitKind.Reused:
                {
                    TinyWait w = reused ??= site.host(this);
                    site.restart?.Invoke(this, w);
                    return w;
                }
                case WaitKind.Host:
                    return site.host(this) ?? throw new TinyRuntimeException(site.call.name.span, $"'{site.call.function.name}' gave no wait");
                default:
                    throw new TinyRuntimeException(site.call.name.span, $"'{site.call.function.name}' has no implementation in this language");
            }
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
            if (_advancing || Status != ExecutionStatus.Running || w.site == null || w.flow.Wait != w) return;
            Flow saved = _currentFlow;
            Current = w.flow;
            try
            {
                w.site.rerun(this);
            }
            catch (Exception e)
            {
                Fail(e, w.Statement.span);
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

        /// <summary>A compiled expression evaluated as seen from <paramref name="flow"/>.</summary>
        internal T EvaluateIn<T>(Flow flow, Func<Execution, T> code)
        {
            Flow saved = _currentFlow;
            Current = flow;
            try
            {
                return code(this);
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
            List<Flow> flows = RentFlows();
            try
            {
                foreach (Flow flow in flows)
                {
                    if (Status != ExecutionStatus.Running) break;
                    TinyWait w = flow.Wait;
                    if (w == null || !w.IsOver) continue;
                    any = true;
                    flow.Wait = null;
                    Current = flow;
                    try
                    {
                        w.site?.rerun(this);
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
            }
            finally
            {
                ReturnFlows();
            }
            return any;
        }

        /// <summary>Lets the change-driven waits check themselves. True when one is newly over.</summary>
        bool RecheckWatchers()
        {
            bool tasks = _tasksChanged;
            _tasksChanged = false;
            if (watchers.Count == 0) return false;
            bool over = false;
            _rechecking.Clear();
            _rechecking.AddRange(watchers);
            foreach (TinyWait w in _rechecking)
            {
                if (w.IsOver || Status != ExecutionStatus.Running) continue;
                w.Recheck(tasks);
                over |= w.IsOver;
            }
            _rechecking.Clear();
            return over;
        }

        /// <summary>A run that used up its steps without waiting yields to the next tick instead of freezing.</summary>
        void YieldFlows()
        {
            List<Flow> flows = RentFlows();
            try
            {
                foreach (Flow flow in flows)
                {
                    if (!CanRun(flow)) continue;
                    NextTickWait w = new();
                    w.Attach(this, flow, null);
                    flow.Wait = w;
                    w.Start();
                }
            }
            finally
            {
                ReturnFlows();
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
