using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    public enum WaitKind
    {
        /// <summary>WaitSeconds(t): scaled time, frozen while paused.</summary>
        Seconds,
        /// <summary>WaitFrame(): until the next tick.</summary>
        Frame,
        /// <summary>WaitUntil(cond): the condition is evaluated again every tick.</summary>
        Until,
        /// <summary>A blocking C# coroutine registered with AddCoroutine.</summary>
        Coroutine,
        /// <summary>WaitAll(tasks): until every task has finished.</summary>
        All,
        /// <summary>WaitAny(tasks): until one task has finished.</summary>
        Any,
    }

    /// <summary>
    /// What a flow is waiting for. Waits happen only between statements (as whole statements), so
    /// the value stack is always empty here; the pointer stays on the wait statement.
    /// </summary>
    public sealed class ActiveWait
    {
        public readonly WaitKind kind;
        public Statement Statement { get; internal set; }
        public CallExpression Call { get; internal set; }

        /// <summary>WaitSeconds: its length and the scaled time waited so far.</summary>
        public float Duration { get; internal set; }
        public float Elapsed { get; internal set; }
        /// <summary>WaitUntil: the condition's value at the last check.</summary>
        public bool LastCondition { get; internal set; }

        internal readonly Stack<IEnumerator> coroutine = new();

        /// <summary>Disposes a C# coroutine that hasn't finished, so its finally blocks run (unsubscribing, for example).</summary>
        internal void End()
        {
            while (coroutine.Count > 0) (coroutine.Pop() as IDisposable)?.Dispose();
        }
        internal float coroutineDelay;
        /// <summary>A C# coroutine's own progress report (yield return a <see cref="ProgressReport"/>), 0 until it reports.</summary>
        public float ReportedProgress { get; internal set; }
        internal object[] tasks;
        internal int ticksSeen;

        internal ActiveWait(WaitKind kind, Statement statement, CallExpression call)
        {
            this.kind = kind;
            Statement = statement;
            Call = call;
        }

        /// <summary>WaitSeconds: the time left. Settable while paused (the Inspector's draggable bar).</summary>
        public float Remaining
        {
            get => Math.Max(0, Duration - Elapsed);
            set => Elapsed = Math.Max(0, Math.Min(Duration, Duration - value));
        }

        /// <summary>0..1 where it can be measured (WaitSeconds, WaitAll, WaitAny), otherwise 0.</summary>
        public float Progress
        {
            get
            {
                switch (kind)
                {
                    case WaitKind.Seconds:
                        return Duration > 0 ? Math.Min(1, Elapsed / Duration) : 1;
                    case WaitKind.Coroutine:
                        return ReportedProgress;
                    case WaitKind.All:
                    case WaitKind.Any:
                        // WaitAll: the average of its tasks (2 done + 1 half done = 5/6); WaitAny: the maximum.
                        if (tasks == null || tasks.Length == 0) return 1;
                        float sum = 0, max = 0;
                        foreach (object t in tasks)
                        {
                            float p = t is TaskHandle h ? (h.IsRunning ? h.Progress : 1) : 1;
                            sum += p;
                            if (p > max) max = p;
                        }
                        return kind == WaitKind.All ? sum / tasks.Length : max;
                    default:
                        return 0;
                }
            }
        }

        /// <summary>Text for the Inspector's value column: "1.2 / 2 s", the condition ("false"), or "".</summary>
        public string Text
        {
            get
            {
                switch (kind)
                {
                    case WaitKind.Seconds:
                        return Elapsed.ToString("0.0", CultureInfo.InvariantCulture) + " / " + ValueText.Float(Duration) + " s";
                    case WaitKind.Until:
                        return LastCondition ? "true" : "false";
                    case WaitKind.Coroutine:
                        return Call.Function.Name + "…";
                    case WaitKind.All:
                    case WaitKind.Any:
                        int done = 0;
                        foreach (object t in tasks) if (!(t is TaskHandle h) || !h.IsRunning) done++;
                        return done + "/" + tasks.Length + " done";
                    default:
                        return "";
                }
            }
        }
    }

    public sealed partial class Execution
    {
        /// <summary>
        /// Starts the wait of a wait statement or blocking coroutine call. A wait that is already
        /// satisfied (WaitSeconds(0), a true WaitUntil, a coroutine that ends before its first yield,
        /// finished tasks) doesn't wait at all.
        /// </summary>
        void BeginWait(Flow flow, Statement statement, CallExpression call)
        {
            FunctionSymbol fn = call.Function;
            var args = new object[call.Arguments.Count];
            if (fn.Name != "WaitUntil" || !fn.IsIntrinsic)
                for (int i = 0; i < args.Length; i++) args[i] = Evaluate(call.Arguments[i]);

            ActiveWait wait;
            if (fn.Kind == FunctionKind.Coroutine)
            {
                if (!(fn.HostData is HostFunction start))
                    throw new TinyRuntimeException(call.Name.Span, $"'{fn.Name}' has no implementation in this language");
                object started;
                try
                {
                    started = start(args);
                }
                catch (Exception ex)
                {
                    throw new TinyRuntimeException(call.Name.Span, $"'{fn.Name}' failed: {ex.GetType().Name}: {ex.Message}");
                }
                wait = new(WaitKind.Coroutine, statement, call);
                if (started is IEnumerator routine) wait.coroutine.Push(routine);
                if (wait.coroutine.Count == 0 || RunCoroutine(wait, 0)) return;
            }
            else
            {
                switch (fn.Name)
                {
                    case "WaitSeconds":
                        wait = new(WaitKind.Seconds, statement, call) { Duration = (float)args[0] };
                        if (!(wait.Duration > 0)) return; // 0, negative or NaN: no wait
                        break;
                    case "WaitFrame":
                        wait = new(WaitKind.Frame, statement, call);
                        break;
                    case "WaitUntil":
                        wait = new(WaitKind.Until, statement, call);
                        wait.LastCondition = EvaluateBool(call.Arguments[0]);
                        if (wait.LastCondition) return;
                        break;
                    case "WaitAll":
                    case "WaitAny":
                        // WaitAll / WaitAny(List<task>): the tasks the list holds when the wait starts.
                        object[] tasks = args.Length == 1 && args[0] is List<TaskHandle> list ? list.ToArray() : args;
                        wait = new(fn.Name == "WaitAll" ? WaitKind.All : WaitKind.Any, statement, call) { tasks = tasks };
                        if (TasksDone(wait)) return;
                        break;
                    default:
                        throw new TinyRuntimeException(call.Name.Span, $"Unknown wait '{fn.Name}'");
                }
            }
            flow.Wait = wait;
        }

        /// <summary>One tick of a wait. True when it is over.</summary>
        bool AdvanceWait(ActiveWait w, float deltaTime)
        {
            w.ticksSeen++;
            switch (w.kind)
            {
                case WaitKind.Seconds:
                    if (deltaTime > 0) w.Elapsed += deltaTime;
                    return w.Elapsed >= w.Duration;
                case WaitKind.Frame:
                    return true;
                case WaitKind.Until:
                    w.LastCondition = EvaluateBool(w.Call.Arguments[0]);
                    return w.LastCondition;
                case WaitKind.Coroutine:
                    return RunCoroutine(w, deltaTime);
                default:
                    return TasksDone(w);
            }
        }

        /// <summary>How much time one ⏭ gives a waiting flow (scaled seconds).</summary>
        public const float StepSeconds = 0.1f;

        /// <summary>
        /// The ⏭ on a waiting flow: the wait gets <see cref="StepSeconds"/> at most, so a WaitSeconds is
        /// stepped through slowly (a C# coroutine's number wait too, then it runs one of its own steps).
        /// WaitAll / WaitAny check their tasks (which step too), WaitFrame ends, and WaitUntil is skipped
        /// (its condition may never come true while paused). True when it is over.
        /// </summary>
        bool StepWait(ActiveWait w)
        {
            switch (w.kind)
            {
                case WaitKind.Seconds:
                    w.Elapsed = Math.Min(w.Duration, w.Elapsed + StepSeconds);
                    return w.Elapsed >= w.Duration;
                case WaitKind.Coroutine:
                    if (w.coroutineDelay > StepSeconds)
                    {
                        w.coroutineDelay -= StepSeconds;
                        return false;
                    }
                    w.coroutineDelay = 0;
                    return RunCoroutine(w, 0);
                case WaitKind.All:
                case WaitKind.Any:
                    return TasksDone(w);
                default:
                    return true;
            }
        }

        static bool TasksDone(ActiveWait w)
        {
            bool all = true, any = false;
            foreach (object t in w.tasks)
            {
                bool done = !(t is TaskHandle h) || !h.IsRunning;
                all &= done;
                any |= done;
            }
            return w.kind == WaitKind.All ? all : any || w.tasks.Length == 0;
        }

        /// <summary>
        /// Runs a C# coroutine like Unity does: until its next yield. "yield return null" (or anything
        /// unknown) waits one tick, a number waits that many scaled seconds, a nested IEnumerator runs
        /// right away and the parent continues when it ends. True when the coroutine is finished.
        /// </summary>
        bool RunCoroutine(ActiveWait w, float deltaTime)
        {
            if (w.coroutineDelay > 0)
            {
                w.coroutineDelay -= deltaTime;
                if (w.coroutineDelay > 0) return false;
            }
            for (int guard = 0; guard < 100_000; guard++)
            {
                if (w.coroutine.Count == 0) return true;
                IEnumerator top = w.coroutine.Peek();
                bool moved;
                try
                {
                    moved = top.MoveNext();
                }
                catch (Exception ex)
                {
                    throw new TinyRuntimeException(w.Call.Name.Span, $"'{w.Call.Function.Name}' failed: {ex.GetType().Name}: {ex.Message}");
                }
                if (!moved)
                {
                    w.coroutine.Pop();
                    continue;
                }
                switch (top.Current)
                {
                    case ProgressReport report:
                        w.ReportedProgress = report.value; // not a wait: the coroutine goes on in the same tick
                        continue;
                    case IEnumerator nested:
                        w.coroutine.Push(nested);
                        continue;
                    case float f:
                        w.coroutineDelay = f;
                        return false;
                    case int i:
                        w.coroutineDelay = i;
                        return false;
                    case double d:
                        w.coroutineDelay = (float)d;
                        return false;
                    default:
                        return false;
                }
            }
            throw new TinyRuntimeException(w.Call.Name.Span, $"'{w.Call.Function.Name}' never yields");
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
