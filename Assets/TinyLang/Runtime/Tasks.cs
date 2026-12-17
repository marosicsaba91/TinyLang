using System.Collections.Generic;
using System.Globalization;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    /// <summary>
    /// A task started with <c>fork</c>: a green thread of the run that started it. One handle per fork site, reused
    /// each time the fork starts again (a fork starts again only after its last task ended). It takes turns with
    /// the main flow one statement at a time, so two tasks never interleave inside an expression.
    /// </summary>
    public sealed class ForkTask : TaskHandle
    {
        readonly Execution _run;
        /// <summary>The task's flow: its pointer (fork blocks) and its wait.</summary>
        public readonly Flow flow;
        /// <summary>The variable it was assigned to, or the forked function's name.</summary>
        public string name { get; private set; }
        /// <summary>The statement with the fork (the Inspector marks its line with ▷ while the task runs).</summary>
        public Statement ForkStatement { get; internal set; }
        public ForkExpression Fork { get; internal set; }
        /// <summary>The task whose fork block started this one, or null for the main code: stopping it stops this too.</summary>
        public ForkTask Parent { get; internal set; }
        int _runId;
        /// <summary>Counts the starts of this fork site: a task value stored before the latest start reads as finished.</summary>
        internal int generation;

        internal ForkTask(Execution run, Flow flow)
        {
            _run = run;
            this.flow = flow;
        }

        /// <summary>The fork site starts again: this handle now stands for the new task.</summary>
        internal void Restart(ForkCode code, ForkTask parent)
        {
            name = code.name;
            ForkStatement = code.statement;
            Fork = code.fork;
            Parent = parent;
            _runId = _run.RunId;
            generation++;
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
            _run.TasksChanged();
            foreach (ForkTask t in _run.Tasks)
                if (t.Parent == this) t.Stop();
        }

        /// <summary>"fx: 2/3 · wait seconds 0.4/1.5 s" — the same text in logs and in the Inspector.</summary>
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
                    text += (steps ? " ·" : "") + " " + flow.Wait.Describe();
                return text;
            }
        }

        public override string ToString() => StatusText;
    }

    public sealed partial class Execution
    {
        readonly List<ForkTask> _tasks = [];
        /// <summary>The flows of the tasks this run started, in start order (a fork that starts again moves to the end).</summary>
        readonly List<Flow> _taskFlows = [];
        /// <summary>One flow per fork block, made at its first start and reused.</summary>
        Flow[] _forkFlows;
        Flow _currentFlow;

        /// <summary>The flow whose statement is running (variables resolve through it).</summary>
        internal Flow Current
        {
            get => _currentFlow ?? main;
            set => _currentFlow = value;
        }

        /// <summary>Every task this run started, in start order (finished and stopped ones included).</summary>
        public IReadOnlyList<ForkTask> Tasks => _tasks;

        readonly List<List<Flow>> _flowLists = [];
        int _flowDepth;

        /// <summary>The main flow, then every task flow in start order: a snapshot (reused lists, give it back with <see cref="ReturnFlows"/>).</summary>
        List<Flow> RentFlows()
        {
            if (_flowDepth == _flowLists.Count) _flowLists.Add([]);
            List<Flow> flows = _flowLists[_flowDepth++];
            flows.Clear();
            flows.Add(main);
            flows.AddRange(_taskFlows);
            return flows;
        }

        void ReturnFlows() => _flowDepth--;

        void StopTasks()
        {
            foreach (ForkTask t in _tasks) t.Stop();
        }

        /// <summary>
        /// Starts a task. The task sees the shared top-level variables and rows, and a copy of every
        /// block variable visible where it was forked (taken now: each loop iteration's task keeps its
        /// own values).
        /// </summary>
        internal ForkTask StartFork(ForkCode fork)
        {
            Flow flow = _forkFlows[fork.id];
            // One pointer per fork block: a fork can't start again while its previous instance runs.
            if (flow?.Task != null && flow.Task.IsRunning)
                throw new TinyRuntimeException(fork.statement.Span,
                    $"This fork is still running ('{flow.Task.name}'): wait for it or Stop it before it starts again, a fork runs only once at a time");

            Flow parent = Current;
            if (flow == null)
            {
                _forkFlows[fork.id] = flow = new Flow { vars = new Slots(Program.SlotCount), captured = new Slots(Program.SlotCount) };
                flow.Prepare(Program);
                flow.Task = new ForkTask(this, flow);
            }
            else
            {
                flow.Clear();
                flow.vars.Clear();
                flow.captured.Clear();
            }
            Slots captured = flow.captured;
            if (parent.vars != null)
            {
                for (int s = 0; s < captured.Count; s++)
                {
                    if (parent.captured.has[s]) captured.Copy(s, parent.captured);
                    if (parent.vars.has[s]) captured.Copy(s, parent.vars);
                }
            }
            else
            {
                foreach (int s in Program.blockSlots)
                    if (shared.has[s]) captured.Copy(s, shared);
            }

            ForkTask task = flow.Task;
            task.Restart(fork, parent.Task);
            if (fork.variableSlot >= 0 && captured.has[fork.variableSlot]) captured.SetTask(fork.variableSlot, task);
            _tasks.Remove(task);
            _tasks.Add(task);
            _taskFlows.Remove(flow);
            _taskFlows.Add(flow);

            Current = flow;
            try
            {
                if (fork.body != null)
                {
                    PushBlock(flow, fork.body);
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
