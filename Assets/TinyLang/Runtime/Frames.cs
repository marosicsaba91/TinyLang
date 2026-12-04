using System.Collections.Generic;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    /// <summary>
    /// One level of the statement pointer. A flow's frames, from the outermost block to the innermost,
    /// are its whole position: there is no hidden C# call stack, so a run can stop between any two
    /// statements and continue later.
    /// </summary>
    public abstract class Frame
    {
        /// <summary>The variables this frame owns: reset to default when it is entered, dropped when it is left.</summary>
        public readonly VariableSymbol[] Locals;

        protected Frame(VariableSymbol[] locals)
        {
            Locals = locals;
        }

        /// <summary>The statement this level points at (a whole statement, or a loop / if header).</summary>
        public abstract Statement Current { get; }
    }

    /// <summary>A list of statements: the script body, or the body of an if / while / for / fork.</summary>
    public sealed class BlockFrame : Frame
    {
        /// <summary>The block, or null for the script's top level.</summary>
        public readonly Block Block;
        public readonly List<Statement> Statements;
        /// <summary>Index of the next statement to run.</summary>
        public int Index;

        public BlockFrame(Block block, List<Statement> statements, VariableSymbol[] locals) : base(locals)
        {
            Block = block;
            Statements = statements;
        }

        public bool IsDone => Index >= Statements.Count;
        public override Statement Current => Index < Statements.Count ? Statements[Index] : null;
    }

    public enum LoopPhase
    {
        /// <summary>for only: run the initializer next.</summary>
        Initializer,
        /// <summary>Evaluate the condition next (the pointer is on the loop header).</summary>
        Condition,
        /// <summary>The body block is running, or has just ended.</summary>
        Body,
        /// <summary>for only: run the step next.</summary>
        Step,
    }

    public sealed class WhileFrame : Frame
    {
        public readonly WhileStatement Loop;
        public LoopPhase Phase = LoopPhase.Condition;

        public WhileFrame(WhileStatement loop) : base(new VariableSymbol[0])
        {
            Loop = loop;
        }

        public override Statement Current => Loop;
    }

    /// <summary>A for loop. Its loop variable is one of this frame's locals: an ordinary variable.</summary>
    public sealed class ForFrame : Frame
    {
        public readonly ForStatement Loop;
        public LoopPhase Phase;

        public ForFrame(ForStatement loop, VariableSymbol[] locals) : base(locals)
        {
            Loop = loop;
            Phase = loop.Initializer != null ? LoopPhase.Initializer : LoopPhase.Condition;
        }

        public override Statement Current
        {
            get
            {
                switch (Phase)
                {
                    case LoopPhase.Initializer: return Loop.Initializer;
                    case LoopPhase.Step: return Loop.Step;
                    default: return Loop;
                }
            }
        }
    }

    /// <summary>
    /// One thread of execution: a stack of frames. A run has one main flow; forked tasks (a later step)
    /// will each get their own flow, sharing the run's variables.
    /// </summary>
    public sealed class Flow
    {
        readonly List<Frame> _frames = new List<Frame>();

        /// <summary>Outermost first.</summary>
        public IReadOnlyList<Frame> Frames => _frames;
        /// <summary>No statements left. (A last wait may still be running: see <see cref="Wait"/>.)</summary>
        public bool IsFinished => _frames.Count == 0;
        internal Frame Top => _frames[_frames.Count - 1];

        internal void Push(Frame f) => _frames.Add(f);

        internal Frame Pop()
        {
            Frame f = Top;
            _frames.RemoveAt(_frames.Count - 1);
            return f;
        }

        internal void ReplaceFrames(List<Frame> frames)
        {
            _frames.Clear();
            _frames.AddRange(frames);
        }

        internal void Clear()
        {
            _frames.Clear();
            Wait = null;
            HeldLine = 0;
            Progress = 0;
        }

        /// <summary>
        /// This flow's 'progress' as the code set it (not clamped): the main code's, or the fork block's.
        /// See <see cref="Execution.Progress"/> and <see cref="ForkTask.Progress"/> for the 0..1 value.
        /// </summary>
        public float Progress { get; internal set; }

        /// <summary>
        /// The line this flow last ran a unit on or stopped at a breakpoint on (0: none). A breakpoint
        /// stops the flow only when it arrives on another line, so Continue moves on and a for header's
        /// condition doesn't stop again right after its step.
        /// </summary>
        internal int HeldLine;

        /// <summary>The wait this flow is in (its pointer stays on the wait statement), or null.</summary>
        public ActiveWait Wait { get; internal set; }

        /// <summary>The task this flow runs, or null for the main flow.</summary>
        public ForkTask Task { get; internal set; }

        // A task flow keeps its own block variables (null for the main flow, which uses the run's) and
        // copies of the enclosing block variables taken when it was forked.
        internal Dictionary<Tiny.Compiler.VariableSymbol, object> Vars;
        internal Dictionary<Tiny.Compiler.VariableSymbol, object> Captured;
        internal bool Stopped;

        /// <summary>The statement the innermost level points at, or null when the flow has finished.</summary>
        public Statement CurrentStatement => Wait != null ? Wait.Statement : _frames.Count == 0 ? null : Top.Current;
    }
}
