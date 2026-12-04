using System.Collections.Generic;
using System.Globalization;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    /// <summary>
    /// A task started with <c>fork</c>: a green thread of the run that started it. It takes turns with
    /// the main flow one statement at a time, so two tasks never interleave inside an expression.
    /// </summary>
    public sealed class ForkTask : TaskHandle
    {
        readonly Execution _run;
        /// <summary>The task's flow: its pointer (fork blocks) and its wait.</summary>
        public readonly Flow Flow;
        /// <summary>The variable it was assigned to, or the forked function's name.</summary>
        public readonly string Name;
        /// <summary>The statement with the fork (the Inspector marks its line with ▷ while the task runs).</summary>
        public Statement ForkStatement { get; internal set; }
        public ForkExpression Fork { get; internal set; }
        readonly int _runId;

        internal ForkTask(Execution run, Flow flow, string name, Statement statement, ForkExpression fork)
        {
            _run = run;
            Flow = flow;
            Name = name;
            ForkStatement = statement;
            Fork = fork;
            _runId = run.RunId;
        }

        bool Alive => _run.RunId == _runId && _run.Status == ExecutionStatus.Running;

        public bool IsStopped => Flow.Stopped;
        public bool IsFinished => Flow.IsFinished && Flow.Wait == null && !Flow.Stopped;

        public override bool IsRunning => Alive && !Flow.Stopped && !(Flow.IsFinished && Flow.Wait == null);

        /// <summary>
        /// 0..1: finished statements of the fork block / its statements, with the current wait filling
        /// its own step.
        /// </summary>
        public override float Progress
        {
            get
            {
                if (IsFinished) return 1;
                float wait = Flow.Wait?.Progress ?? 0;
                if (Fork.Body == null || Flow.Frames.Count == 0) return Flow.Stopped ? 0 : wait;
                var root = (BlockFrame)Flow.Frames[0];
                int total = root.Statements.Count;
                if (total == 0) return 1;
                // The root's index is past the statement in progress (a loop, a block, or a wait).
                bool inProgress = Flow.Frames.Count > 1 || Flow.Wait != null;
                int done = root.Index - (inProgress ? 1 : 0);
                if (done < 0) done = 0;
                float p = (done + (Flow.Frames.Count == 1 ? wait : 0)) / total;
                return p > 1 ? 1 : p;
            }
        }

        public override void Stop()
        {
            if (Flow.Stopped || IsFinished) return;
            Flow.Clear();
            Flow.Stopped = true;
        }

        /// <summary>"fx: 2/3 · WaitSeconds 0.4/1.5 s" — the same text in logs and in the Inspector.</summary>
        public override string StatusText
        {
            get
            {
                if (Flow.Stopped) return Name + ": stopped";
                if (IsFinished) return Name + ": done";
                string text = Name + ":";
                bool steps = Fork.Body != null && Flow.Frames.Count > 0;
                if (steps)
                {
                    var root = (BlockFrame)Flow.Frames[0];
                    int index = root.Index - (Flow.Frames.Count > 1 || Flow.Wait != null ? 1 : 0);
                    if (index < 0) index = 0;
                    text += " " + (index + 1).ToString(CultureInfo.InvariantCulture) + "/" + root.Statements.Count.ToString(CultureInfo.InvariantCulture);
                }
                if (Flow.Wait != null)
                    text += (steps ? " ·" : "") + " " + Describe(Flow.Wait);
                return text;
            }
        }

        static string Describe(ActiveWait w)
        {
            switch (w.Kind)
            {
                case WaitKind.Seconds:
                    return "WaitSeconds " + w.Elapsed.ToString("0.0", CultureInfo.InvariantCulture) + "/" + ValueText.Float(w.Duration) + " s";
                case WaitKind.Frame: return "WaitFrame";
                case WaitKind.Until: return "WaitUntil " + (w.LastCondition ? "true" : "false");
                case WaitKind.All: return "WaitAll";
                case WaitKind.Any: return "WaitAny";
                default: return w.Call.Function.Name + "…";
            }
        }

        public override string ToString() => StatusText;
    }

    public sealed partial class Execution
    {
        readonly List<ForkTask> _tasks = new List<ForkTask>();
        Flow _currentFlow;

        /// <summary>The flow whose statement is running (variables resolve through it).</summary>
        Flow _current
        {
            get => _currentFlow ?? Main;
            set => _currentFlow = value;
        }

        /// <summary>Every task this run started, in start order (finished and stopped ones included).</summary>
        public IReadOnlyList<ForkTask> Tasks => _tasks;

        /// <summary>The main flow, then every task flow in start order (a snapshot).</summary>
        List<Flow> Flows()
        {
            var flows = new List<Flow>(_tasks.Count + 1) { Main };
            foreach (ForkTask t in _tasks) flows.Add(t.Flow);
            return flows;
        }

        /// <summary>The flows in order, but those waiting on WaitAll / WaitAny last (each group keeps its order).</summary>
        static List<Flow> StableJoinOrder(List<Flow> flows)
        {
            var result = new List<Flow>(flows.Count);
            foreach (Flow f in flows)
                if (!IsJoin(f)) result.Add(f);
            foreach (Flow f in flows)
                if (IsJoin(f)) result.Add(f);
            return result;
        }

        static bool IsJoin(Flow f) => f.Wait != null && (f.Wait.Kind == WaitKind.All || f.Wait.Kind == WaitKind.Any);

        void StopTasks()
        {
            foreach (ForkTask t in _tasks) t.Stop();
        }

        /// <summary>
        /// Starts a task. The task sees the shared top-level variables and rows, and a copy of every
        /// block variable visible where it was forked (taken now: each loop iteration's task keeps its
        /// own values).
        /// </summary>
        ForkTask StartFork(ForkExpression fork, Statement statement, string name)
        {
            // One pointer per fork block: a fork can't start again while its previous instance runs.
            foreach (ForkTask t in _tasks)
                if (t.Fork == fork && t.IsRunning)
                    throw new TinyRuntimeException(statement.Span,
                        $"This fork is still running ('{t.Name}'): wait for it or Stop it before it starts again, a fork runs only once at a time");

            Flow parent = _current;
            var flow = new Flow
            {
                Vars = new Dictionary<VariableSymbol, object>(),
                Captured = new Dictionary<VariableSymbol, object>(),
            };
            if (parent.Vars != null)
            {
                foreach (KeyValuePair<VariableSymbol, object> kv in parent.Captured) flow.Captured[kv.Key] = kv.Value;
                foreach (KeyValuePair<VariableSymbol, object> kv in parent.Vars) flow.Captured[kv.Key] = kv.Value;
            }
            else
            {
                foreach (KeyValuePair<VariableSymbol, object> kv in _values)
                    if (kv.Key.ScopeDepth > 0) flow.Captured[kv.Key] = kv.Value;
            }

            var task = new ForkTask(this, flow, name, statement, fork);
            flow.Task = task;
            _tasks.Add(task);

            _current = flow;
            try
            {
                if (fork.Body != null)
                {
                    PushBlock(flow, fork.Body);
                    Settle(flow);
                }
            }
            finally
            {
                _current = parent;
            }
            return task;
        }
    }
}
