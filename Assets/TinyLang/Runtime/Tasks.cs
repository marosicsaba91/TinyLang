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
        public readonly Flow flow;
        /// <summary>The variable it was assigned to, or the forked function's name.</summary>
        public readonly string name;
        /// <summary>The statement with the fork (the Inspector marks its line with ▷ while the task runs).</summary>
        public Statement ForkStatement { get; internal set; }
        public ForkExpression Fork { get; internal set; }
        /// <summary>The task whose fork block started this one, or null for the main code: stopping it stops this too.</summary>
        public ForkTask Parent { get; internal set; }
        readonly int _runId;

        internal ForkTask(Execution run, Flow flow, string name, Statement statement, ForkExpression fork)
        {
            _run = run;
            this.flow = flow;
            this.name = name;
            ForkStatement = statement;
            Fork = fork;
            _runId = run.RunId;
        }

        bool Alive => _run.RunId == _runId && _run.Status == ExecutionStatus.Running;

        /// <summary>It has ended: it ran to its end, or it was stopped.</summary>
        public bool IsFinished => flow.IsFinished && flow.Wait == null;

        public override bool IsRunning => Alive && !IsFinished;

        /// <summary>
        /// 0..1: what the fork block set its 'prog' to (clamped), 1 once it has finished (also when stopped).
        /// A block that doesn't use 'prog' (<see cref="UsesProgress"/>) is 0 until it finishes.
        /// </summary>
        public override float Progress => IsFinished ? 1 : Execution.Clamp01(flow.Progress);

        /// <summary>The fork block sets 'prog': the Inspector shows a bar for it.</summary>
        public bool UsesProgress => Fork != null && Fork.UsesProgress;

        public override void Stop()
        {
            if (IsFinished) return;
            flow.Clear();
            foreach (ForkTask t in _run.Tasks)
                if (t.Parent == this) t.Stop();
        }

        /// <summary>"fx: 2/3 · wait Seconds 0.4/1.5 s" — the same text in logs and in the Inspector.</summary>
        public override string StatusText
        {
            get
            {
                if (IsFinished) return name + ": done";
                string text = name + ":";
                bool steps = Fork.Body != null && Fork.Body.Statements.Count > 1 && flow.Frames.Count > 0;
                if (steps)
                {
                    var root = (BlockFrame)flow.Frames[0];
                    int index = root.index - (flow.Frames.Count > 1 || flow.Wait != null ? 1 : 0);
                    if (index < 0) index = 0;
                    text += " " + (index + 1).ToString(CultureInfo.InvariantCulture) + "/" + root.statements.Count.ToString(CultureInfo.InvariantCulture);
                }
                if (flow.Wait != null)
                    text += (steps ? " ·" : "") + " " + Describe(flow.Wait);
                return text;
            }
        }

        static string Describe(ActiveWait w)
        {
            switch (w.kind)
            {
                case WaitKind.Seconds:
                    return "wait Seconds " + w.Elapsed.ToString("0.0", CultureInfo.InvariantCulture) + "/" + ValueText.Float(w.Duration) + " s";
                case WaitKind.Frame: return "wait Frame";
                case WaitKind.Until: return "wait until " + (w.LastCondition ? "true" : "false");
                case WaitKind.All: return "wait all";
                case WaitKind.Any: return "wait any";
                default: return "wait " + w.Call.Function.Name + "…";
            }
        }

        public override string ToString() => StatusText;
    }

    public sealed partial class Execution
    {
        readonly List<ForkTask> _tasks = [];
        Flow _currentFlow;

        /// <summary>The flow whose statement is running (variables resolve through it).</summary>
        Flow Current
        {
            get => _currentFlow ?? main;
            set => _currentFlow = value;
        }

        /// <summary>Every task this run started, in start order (finished and stopped ones included).</summary>
        public IReadOnlyList<ForkTask> Tasks => _tasks;

        /// <summary>The main flow, then every task flow in start order (a snapshot).</summary>
        List<Flow> Flows()
        {
            var flows = new List<Flow>(_tasks.Count + 1) { main };
            foreach (ForkTask t in _tasks) flows.Add(t.flow);
            return flows;
        }

        /// <summary>The flows in order, but those waiting on 'wait all' / 'wait any' last (each group keeps its order).</summary>
        static List<Flow> StableJoinOrder(List<Flow> flows)
        {
            var result = new List<Flow>(flows.Count);
            foreach (Flow f in flows)
                if (!IsJoin(f)) result.Add(f);
            foreach (Flow f in flows)
                if (IsJoin(f)) result.Add(f);
            return result;
        }

        static bool IsJoin(Flow f) => f.Wait != null && (f.Wait.kind == WaitKind.All || f.Wait.kind == WaitKind.Any);

        void StopTasks()
        {
            foreach (ForkTask t in _tasks) t.Stop();
        }

        /// <summary>
        /// Starts a task. The task sees the shared top-level variables and rows, and a copy of every
        /// block variable visible where it was forked (taken now: each loop iteration's task keeps its
        /// own values).
        /// </summary>
        /// <param name="variable">The task variable, or null: the fork block's own copy of it already holds the new task.</param>
        ForkTask StartFork(ForkExpression fork, Statement statement, VariableSymbol variable)
        {
            string name = variable?.Name ?? "fork";
            // One pointer per fork block: a fork can't start again while its previous instance runs.
            foreach (ForkTask t in _tasks)
                if (t.Fork == fork && t.IsRunning)
                    throw new TinyRuntimeException(statement.Span,
                        $"This fork is still running ('{t.name}'): wait for it or Stop it before it starts again, a fork runs only once at a time");

            Flow parent = Current;
            var flow = new Flow
            {
                vars = new(),
                captured = new(),
            };
            if (parent.vars != null)
            {
                foreach (KeyValuePair<VariableSymbol, object> kv in parent.captured) flow.captured[kv.Key] = kv.Value;
                foreach (KeyValuePair<VariableSymbol, object> kv in parent.vars) flow.captured[kv.Key] = kv.Value;
            }
            else
            {
                foreach (KeyValuePair<VariableSymbol, object> kv in _values)
                    if (kv.Key.ScopeDepth > 0) flow.captured[kv.Key] = kv.Value;
            }

            var task = new ForkTask(this, flow, name, statement, fork) { Parent = parent.Task };
            if (variable != null && flow.captured.ContainsKey(variable)) flow.captured[variable] = task;
            flow.Task = task;
            _tasks.Add(task);

            Current = flow;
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
                Current = parent;
            }
            return task;
        }
    }
}
