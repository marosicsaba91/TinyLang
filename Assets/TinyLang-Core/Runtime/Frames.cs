using System.Collections.Generic;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    /// <summary>
    /// One level of the statement pointer. A flow's frames, from the outermost block to the innermost,
    /// are its whole position: there is no hidden C# call stack, so a run can stop between any two
    /// statements and continue later. A flow makes each frame once per compiled script and reuses it.
    /// </summary>
    public abstract class Frame
    {
        /// <summary>The variables this frame owns: reset to default when it is entered, dropped when it is left.</summary>
        public readonly VariableSymbol[] locals;
        internal readonly int[] slots;

        protected Frame(VariableSymbol[] locals, int[] slots)
        {
            this.locals = locals;
            this.slots = slots;
        }

        /// <summary>The statement this level points at (a whole statement, or a loop / if header).</summary>
        public abstract Statement Current { get; }
    }

    /// <summary>A list of statements: the script body, or the body of an if / while / for / fork.</summary>
    public sealed class BlockFrame : Frame
    {
        internal readonly BlockCode code;
        /// <summary>Index of the next statement to run.</summary>
        public int index;

        internal BlockFrame(BlockCode code) : base(code.locals, code.slots)
        {
            this.code = code;
        }

        /// <summary>The block, or null for the script's top level.</summary>
        public Block block => code.block;
        public List<Statement> statements => code.statements;
        public bool IsDone => index >= code.statements.Count;
        public override Statement Current => index < code.statements.Count ? code.statements[index] : null;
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
        internal readonly StatementCode code;
        public LoopPhase phase = LoopPhase.Condition;

        internal WhileFrame(StatementCode code) : base(code.locals, code.slots)
        {
            this.code = code;
        }

        public WhileStatement loop => (WhileStatement)code.statement;
        public override Statement Current => code.statement;
    }

    /// <summary>A for loop. Its loop variable is one of this frame's locals: an ordinary variable.</summary>
    public sealed class ForFrame : Frame
    {
        internal readonly StatementCode code;
        public LoopPhase phase;
        /// <summary>
        /// A 'for … in' loop: the items (a map's keys or pairs) taken when it started, and the next
        /// position. Not taken in a frame rebuilt after an edit or a pointer move: it takes them again then.
        /// </summary>
        internal ForItems items;
        internal bool hasItems;
        internal int position;

        internal ForFrame(StatementCode code) : base(code.locals, code.slots)
        {
            this.code = code;
        }

        public ForStatement loop => (ForStatement)code.statement;

        internal void Reset()
        {
            phase = loop.initializer != null ? LoopPhase.Initializer : LoopPhase.Condition;
            items?.Clear();
            hasItems = false;
            position = 0;
        }

        public override Statement Current
        {
            get
            {
                switch (phase)
                {
                    case LoopPhase.Initializer: return loop.initializer;
                    case LoopPhase.Step: return loop.step;
                    default: return loop;
                }
            }
        }
    }

    /// <summary>
    /// One thread of execution: a stack of frames. A run has one main flow, and one flow per fork block
    /// (reused each time the fork starts), sharing the run's variables.
    /// </summary>
    public sealed class Flow
    {
        readonly List<Frame> _frames = [];
        Frame[] _cache = [];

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
            heldLine = 0;
            Progress = 0;
        }

        /// <summary>Makes the frames of another compiled script from now on.</summary>
        internal void Prepare(CompiledScript program)
        {
            if (_cache.Length != program.frameCount || _program != program) _cache = new Frame[program.frameCount];
            _program = program;
        }

        CompiledScript _program;

        internal BlockFrame BlockFrame(BlockCode code)
        {
            BlockFrame f = (BlockFrame)(_cache[code.id] ??= new BlockFrame(code));
            f.index = 0;
            return f;
        }

        internal WhileFrame WhileFrame(StatementCode code)
        {
            WhileFrame f = (WhileFrame)(_cache[code.frameId] ??= new WhileFrame(code));
            f.phase = LoopPhase.Condition;
            return f;
        }

        internal ForFrame ForFrame(StatementCode code)
        {
            ForFrame f = (ForFrame)(_cache[code.frameId] ??= new ForFrame(code));
            f.Reset();
            return f;
        }

        /// <summary>
        /// This flow's 'prog' as the code set it (not clamped): the main code's, or the fork block's.
        /// See <see cref="Execution.Progress"/> and <see cref="ForkTask.Progress"/> for the 0..1 value.
        /// </summary>
        public float Progress { get; internal set; }

        /// <summary>
        /// The line this flow last ran a unit on or stopped at a breakpoint on (0: none). A breakpoint
        /// stops the flow only when it arrives on another line, so Continue moves on and a for header's
        /// condition doesn't stop again right after its step.
        /// </summary>
        internal int heldLine;

        TinyWait _wait;

        /// <summary>The wait this flow is parked on (its pointer stays on the wait statement), or null. A wait that is left stops listening.</summary>
        public TinyWait Wait
        {
            get => _wait;
            internal set
            {
                if (_wait != null && _wait != value) _wait.Release();
                _wait = value;
            }
        }

        /// <summary>The task this flow runs, or null for the main flow.</summary>
        public ForkTask Task { get; internal set; }

        // A task flow keeps its own block variables (null for the main flow, which uses the run's) and
        // copies of the enclosing block variables taken when it was forked.
        internal Slots vars;
        internal Slots captured;

        /// <summary>The statement the innermost level points at, or null when the flow has finished.</summary>
        public Statement CurrentStatement => Wait?.Statement ?? (_frames.Count == 0 ? null : Top.Current);
    }
}
