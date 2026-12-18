using System;
using System.Collections.Generic;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    /// <summary>Where every statement of a script sits: its list, its block and the statement that owns the block.</summary>
    sealed class ScriptIndex
    {
        public enum Role
        {
            InList,
            ForInit,
            ForStep,
        }

        public sealed class Location
        {
            public List<Statement> list;
            /// <summary>The block, or null for the script's top level.</summary>
            public Block block;
            public int index;
            public Role role;
            /// <summary>For ForInit / ForStep: the loop.</summary>
            public ForStatement loop;
        }

        public readonly Dictionary<Statement, Location> loc = new();
        /// <summary>The if / while / for that owns a block, or the statement holding the fork of a fork block.</summary>
        public readonly Dictionary<Block, Statement> blockOwner = new();
        public readonly HashSet<Block> forkBodies = [];
        public readonly Dictionary<int, List<Statement>> byLine = new();
        public readonly Dictionary<VariableSymbol, VariableDeclaration> declarationOf = new();

        public ScriptIndex(Script script)
        {
            Visit(script.statements, null);
        }

        void Add(Statement s, Location l)
        {
            loc[s] = l;
            if (!byLine.TryGetValue(s.span.Line, out List<Statement> list)) byLine[s.span.Line] = list = [];
            list.Add(s);
            if (s is VariableDeclaration d && d.symbol != null) declarationOf[d.symbol] = d;
        }

        void Visit(List<Statement> list, Block block)
        {
            for (int i = 0; i < list.Count; i++)
            {
                Statement s = list[i];
                Add(s, new()
                    { list = list, block = block, index = i });
                switch (s)
                {
                    case IfStatement f:
                        foreach (IfBranch b in f.branches) Child(s, b.body);
                        if (f.@else != null) Child(s, f.@else);
                        break;
                    case WhileStatement w:
                        Child(s, w.body);
                        break;
                    case ForStatement loop:
                        if (loop.initializer != null) Add(loop.initializer, new()
                            { list = list, block = block, index = i, role = Role.ForInit, loop = loop });
                        if (loop.step != null) Add(loop.step, new()
                            { list = list, block = block, index = i, role = Role.ForStep, loop = loop });
                        Child(s, loop.body);
                        break;
                    default:
                        ForkExpression fork = ForkOf(s);
                        if (fork?.body != null)
                        {
                            forkBodies.Add(fork.body);
                            Child(s, fork.body);
                        }
                        break;
                }
            }
        }

        void Child(Statement owner, Block body)
        {
            if (body == null) return;
            blockOwner[body] = owner;
            Visit(body.statements, body);
        }

        public static ForkExpression ForkOf(Statement s)
        {
            switch (s)
            {
                case VariableDeclaration d: return d.initializer as ForkExpression;
                case Assignment a: return a.value as ForkExpression;
                case ExpressionStatement e: return e.expression as ForkExpression;
                default: return null;
            }
        }

        /// <summary>The flow root a statement belongs to: null for the main flow, or the fork body.</summary>
        public Block RootOf(Statement s)
        {
            for (int guard = 0; guard < 10_000 && loc.TryGetValue(s, out Location l); guard++)
            {
                Statement owner = l.role == Role.InList ? null : l.loop;
                if (owner != null)
                {
                    s = owner;
                    continue;
                }
                if (l.block == null) return null;
                if (forkBodies.Contains(l.block)) return l.block;
                s = blockOwner[l.block];
            }
            return null;
        }
    }

    /// <summary>Maps the lines of the old text to the new text: unchanged lines by a longest common subsequence, then edited lines by position.</summary>
    static class LineMap
    {
        /// <summary>The lines, trimmed: re-indenting a line (for example after removing the loop around it) doesn't change it.</summary>
        public static string[] Lines(string text)
        {
            string[] lines = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++) lines[i] = lines[i].Trim();
            return lines;
        }

        /// <summary>map[oldLine] = newLine (1-based), 0 when the old line is gone. identical[oldLine] when the text is unchanged.</summary>
        public static int[] Map(string[] a, string[] b, out bool[] identical)
        {
            int n = a.Length, m = b.Length;
            var map = new int[n + 1];
            identical = new bool[n + 1];
            if ((long)n * m > 4_000_000)
            {
                // Too big for the table: keep lines whose text is unique on both sides.
                var countA = new Dictionary<string, int>();
                var posB = new Dictionary<string, int>();
                var countB = new Dictionary<string, int>();
                foreach (string s in a) countA[s] = countA.TryGetValue(s, out int c) ? c + 1 : 1;
                for (int j = 0; j < m; j++)
                {
                    countB[b[j]] = countB.TryGetValue(b[j], out int c) ? c + 1 : 1;
                    posB[b[j]] = j;
                }
                for (int i = 0; i < n; i++)
                    if (countA[a[i]] == 1 && countB.TryGetValue(a[i], out int cb) && cb == 1)
                    {
                        map[i + 1] = posB[a[i]] + 1;
                        identical[i + 1] = true;
                    }
                return map;
            }

            var lcs = new int[n + 1, m + 1];
            for (int i = n - 1; i >= 0; i--)
                for (int j = m - 1; j >= 0; j--)
                    lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

            // Walk the table; between two matched lines, pair the edited lines by position.
            int x = 0, y = 0, gapA = 0, gapB = 0;
            void FlushGap(int endA, int endB)
            {
                for (int k = 0; gapA + k < endA && gapB + k < endB; k++) map[gapA + k + 1] = gapB + k + 1;
            }
            while (x < n && y < m)
            {
                if (a[x] == b[y])
                {
                    FlushGap(x, y);
                    map[x + 1] = y + 1;
                    identical[x + 1] = true;
                    x++;
                    y++;
                    gapA = x;
                    gapB = y;
                }
                else if (lcs[x + 1, y] >= lcs[x, y + 1]) x++;
                else y++;
            }
            FlushGap(n, m);
            return map;
        }
    }

    public sealed partial class Execution
    {
        /// <summary>
        /// Moves a running (usually paused) run onto a recompiled version of its code (spec 5.3):
        /// the pointer stays on the same statement (matched by line text and position), or moves to the
        /// next statement that survived; variables keep their values while name and type match; a
        /// new variable gets its initial value (evaluated now when its declaration is above the
        /// pointer) or default(T); variables no longer in scope are dropped. Every task is moved the
        /// same way. A run that isn't running only carries its values over. Returns false (and changes
        /// nothing) when a source text is unknown.
        /// </summary>
        public bool Recompile(CompiledScript newProgram)
        {
            if (newProgram == null) return false;
            if (newProgram == Program) return true;
            if (Program.source == null || newProgram.source == null) return false;
            // Not running: no pointer to move, only the values (an instance keeps them across edits too).
            if (Status != ExecutionStatus.Running)
            {
                ParkValues();
                main.Clear();
                _tasks.Clear();
                _taskFlows.Clear();
            }

            try
            {
                RemapInto(newProgram);
            }
            catch (Exception e)
            {
                Fail(new TinyRuntimeException(new(0, 0, 1, 1), "The run could not follow the edit: " + e.Message), new(0, 0, 1, 1));
            }
            return true;
        }

        void RemapInto(CompiledScript next)
        {
            CompiledScript old = Program;
            ScriptIndex oldIx = new(old.script);
            ScriptIndex newIx = new(next.script);
            string[] oldLines = LineMap.Lines(old.source), newLines = LineMap.Lines(next.source);
            int[] lineMap = LineMap.Map(oldLines, newLines, out bool[] identical);
            Dictionary<VariableSymbol, VariableSymbol> symbols = MapSymbols(old, next);

            // Old slot → new slot.
            int[] slotMap = new int[old.SlotCount];
            for (int s = 0; s < slotMap.Length; s++)
                slotMap[s] = symbols.TryGetValue(old.slotSymbols[s], out VariableSymbol to) ? next.SlotOf(to) : -1;

            Statement MapStatement(Statement s)
            {
                int line = s.span.Line;
                if (line <= 0 || line >= lineMap.Length || lineMap[line] == 0) return null;
                if (!oldIx.byLine.TryGetValue(line, out List<Statement> before)) return null;
                if (!newIx.byLine.TryGetValue(lineMap[line], out List<Statement> after)) return null;
                int k = before.IndexOf(s);
                return k >= 0 && k < after.Count ? after[k] : after[0];
            }

            bool Identical(Statement s) => s.span.Line > 0 && s.span.Line < identical.Length && identical[s.span.Line];

            Program = next;
            shared = Translate(shared, slotMap, next);
            _shown = Translate(_shown, slotMap, next);
            _kept = Translate(_kept, slotMap, next);
            _waitObjects = new TinyWait[next.waitCount];

            // Header rows (by position) keep their values; new ones get their defaults.
            for (int i = 0; i < next.rows.Length; i++)
            {
                int s = next.rowSlots[i];
                if (!shared.has[s]) shared.Set(s, next.rows[i].symbol.type, RowDefaultSafe(next.rows[i]));
            }

            // The main flow.
            main.Prepare(next);
            RemapFlow(main, null, oldIx, newIx, MapStatement, Identical);

            // Tasks: each running one moves to the flow of its fork block in the new code.
            Flow[] oldForkFlows = _forkFlows;
            _forkFlows = new Flow[next.forkCount];
            _taskFlows.Clear();
            foreach (ForkTask task in _tasks)
            {
                if (!task.IsRunning) continue;
                Statement forkStatement = MapStatement(task.ForkStatement);
                ForkExpression fork = forkStatement != null ? ScriptIndex.ForkOf(forkStatement) : null;
                if (fork?.body == null || !next.forks.TryGetValue(fork, out ForkCode code) || _forkFlows[code.id] != null)
                {
                    task.Stop();
                    continue;
                }
                task.ForkStatement = forkStatement;
                task.Fork = fork;

                Flow flow = task.flow;
                flow.Prepare(next);
                flow.vars = Translate(flow.vars, slotMap, next);
                flow.captured = Translate(flow.captured, slotMap, next);
                _forkFlows[code.id] = flow;
                _taskFlows.Add(flow);
                RemapFlow(flow, fork.body, oldIx, newIx, MapStatement, Identical);
            }

            List<Flow> flows = RentFlows();
            try
            {
                foreach (Flow flow in flows)
                {
                    Current = flow;
                    try { Settle(flow); }
                    finally { Current = main; }
                    // The breakpoint a flow stopped at (or the line it last ran) moves with its line.
                    flow.heldLine = flow.heldLine > 0 && flow.heldLine < lineMap.Length ? lineMap[flow.heldLine] : 0;
                }
            }
            finally
            {
                ReturnFlows();
            }
            if (BreakpointLine > 0) BreakpointLine = BreakpointLine < lineMap.Length ? lineMap[BreakpointLine] : 0;
            UpdateStatus();
        }

        object RowDefaultSafe(HeaderRow row)
        {
            try { return RowDefault(row); }
            catch (Exception) { return RuntimeValues.Default(row.symbol.type); }
        }

        static Slots Translate(Slots store, int[] slotMap, CompiledScript next)
        {
            Slots result = new(next.SlotCount);
            for (int s = 0; s < slotMap.Length; s++)
            {
                int to = slotMap[s];
                if (to < 0 || !store.has[s]) continue;
                result.cells[to] = store.cells[s];
                result.cells[to].owned = false;
                result.has[to] = true;
            }
            return result;
        }

        /// <summary>Old variable → new variable: rows by position and type; others by name and type (and scope depth when the name repeats).</summary>
        static Dictionary<VariableSymbol, VariableSymbol> MapSymbols(CompiledScript old, CompiledScript next)
        {
            Dictionary<VariableSymbol, VariableSymbol> map = new();
            for (int i = 0; i < old.inputs.Count && i < next.inputs.Count; i++)
                if (old.inputs[i].type == next.inputs[i].type) map[old.inputs[i]] = next.inputs[i];
            for (int i = 0; i < old.outputs.Count && i < next.outputs.Count; i++)
                if (old.outputs[i].type == next.outputs[i].type) map[old.outputs[i]] = next.outputs[i];

            Dictionary<string, List<VariableSymbol>> byName = new();
            foreach (VariableSymbol v in next.variables)
            {
                if (v.kind != VariableKind.Local) continue;
                if (!byName.TryGetValue(v.name, out List<VariableSymbol> list)) byName[v.name] = list = [];
                list.Add(v);
            }
            foreach (VariableSymbol v in old.variables)
            {
                if (v.kind != VariableKind.Local || !byName.TryGetValue(v.name, out List<VariableSymbol> candidates)) continue;
                VariableSymbol match = null;
                int matches = 0;
                foreach (VariableSymbol c in candidates)
                    if (c.type == v.type && c.scopeDepth == v.scopeDepth) { match = c; matches++; }
                if (matches != 1)
                {
                    match = null;
                    matches = 0;
                    foreach (VariableSymbol c in candidates)
                        if (c.type == v.type) { match = c; matches++; }
                }
                if (matches == 1) map[v] = match;
            }
            return map;
        }

        /// <summary>Rebuilds one flow's frames on the new code, and its variables.</summary>
        void RemapFlow(Flow flow, Block root, ScriptIndex oldIx, ScriptIndex newIx,
            Func<Statement, Statement> mapStatement, Func<Statement, bool> identical)
        {
            if (flow.IsFinished && flow.Wait == null) return;

            TinyWait wait = flow.Wait;
            Statement oldTarget = wait?.Statement ?? flow.CurrentStatement;
            Statement target = null;
            bool after = false;

            if (oldTarget != null)
            {
                Statement mapped = mapStatement(oldTarget);
                if (mapped != null && newIx.loc.ContainsKey(mapped) && newIx.RootOf(mapped) == root)
                {
                    target = mapped;
                    if (wait?.Statement != null && identical(oldTarget) && mapped.waitCall is CallExpression call &&
                        call.function == wait.Call.function)
                    {
                        // The wait's line is unchanged: it keeps waiting where it was.
                        wait.site = Program.CodeOf(mapped).wait;
                        wait.Statement = mapped;
                        wait.Call = call;
                        after = true;
                    }
                    else
                    {
                        flow.Wait = null; // an edited wait line runs again
                    }
                }
                else
                {
                    flow.Wait = null;
                    foreach (Statement candidate in NextInOrder(oldIx, oldTarget))
                    {
                        Statement m = mapStatement(candidate);
                        if (m != null && newIx.loc.ContainsKey(m) && newIx.RootOf(m) == root)
                        {
                            target = m;
                            break;
                        }
                    }
                }
            }

            List<Frame> frames = target != null ? BuildFrames(flow, newIx, target, after, root) : null;
            flow.ReplaceFrames(frames ?? []);
            if (frames == null)
            {
                flow.Wait = null;
                flow.vars?.Clear();
                return;
            }

            FillFrameVariables(flow, frames, newIx);
        }

        /// <summary>
        /// Gives the variables of a flow's frames their values: kept when the store has one, else the
        /// initial value when declared above the pointer, else default(T); out-of-scope locals are dropped.
        /// </summary>
        void FillFrameVariables(Flow flow, List<Frame> frames, ScriptIndex newIx)
        {
            Slots store = StoreOf(flow);
            bool[] keep = new bool[store.Count];
            // Variables of the frames on the new path: keep, initialize (declared above the pointer) or default.
            Current = flow;
            try
            {
                foreach (Frame f in frames)
                {
                    int executedBelow = f is BlockFrame bf ? bf.index : -1;
                    for (int k = 0; k < f.slots.Length; k++)
                    {
                        int s = f.slots[k];
                        VariableSymbol v = f.locals[k];
                        keep[s] = true;
                        if (store.has[s]) continue;
                        // A value kept from the block's last end comes back, like on a normal entry.
                        if (_kept.has[s])
                        {
                            store.Copy(s, _kept);
                            continue;
                        }
                        bool declaredAbove;
                        if (f is ForFrame ff) declaredAbove = ff.phase != LoopPhase.Initializer;
                        else declaredAbove = newIx.declarationOf.TryGetValue(v, out VariableDeclaration d) &&
                                             newIx.loc.TryGetValue(d, out ScriptIndex.Location dl) && dl.index < executedBelow;
                        if (declaredAbove) store.Set(s, v.type, InitialValue(newIx, v));
                        else store.SetDefault(s, v.type);
                        _shown.Copy(s, store);
                    }
                }
            }
            finally
            {
                Current = main;
            }

            // Drop what is no longer in scope (the main flow keeps the header rows).
            foreach (int s in Program.localSlots)
            {
                if (keep[s] || !store.has[s]) continue;
                _kept.Copy(s, store);
                store.Drop(s);
            }
        }

        /// <summary>
        /// Moves a pointer to another statement (the Inspector's draggable pointer, spec 5.3): the main
        /// pointer, or, for a statement inside a fork block, the pointer of that fork's running task (a
        /// fork block whose task isn't running has no pointer to move). Variables keep their values; a
        /// scope entered this way gets its variables declared above the new position initialized, the
        /// rest at default(T), so a loop entered this way starts its first iteration unless its loop
        /// variable is already set; the flow's current wait is abandoned (a wait moved onto starts fresh).
        /// Without a run, a main-flow target starts one, paused there (see the code).
        /// Returns false when the target can't be reached, or the pointer is already there.
        /// </summary>
        public bool MovePointer(Statement target)
        {
            if (target == null) return false;
            ScriptIndex ix = new(Program.script);
            if (!ix.loc.ContainsKey(target)) return false;
            Block root = ix.RootOf(target);
            if (Status != ExecutionStatus.Running)
            {
                // No run: a pointer set by hand starts one, paused (debug, with the in rows' defaults), at
                // the target. Only the main pointer can be set so; a fork block has no task yet.
                if (root != null) return false;
                StartDebug();
                if (Status != ExecutionStatus.Running) return false;
                IsPaused = true;
                if (main.CurrentStatement == target) return true;
            }
            Flow flow = FlowOf(root);
            if (flow == null || (flow.Wait == null && flow.CurrentStatement == target)) return false;
            flow.Wait = null;
            List<Frame> frames = BuildFrames(flow, ix, target, false, root);
            if (frames == null) return false;
            flow.ReplaceFrames(frames);
            // Continuing from here doesn't stop at a breakpoint on this very line.
            flow.heldLine = target.span.Line;
            BreakpointLine = 0;
            FillFrameVariables(flow, frames, ix);
            UpdateStatus();
            return true;
        }

        /// <summary>The main flow (root null), or the flow of the running task of the fork block <paramref name="root"/>, or null.</summary>
        Flow FlowOf(Block root)
        {
            if (root == null) return main;
            foreach (ForkTask t in _tasks)
                if (t.Fork.body == root && t.IsRunning) return t.flow;
            return null;
        }

        /// <summary>
        /// The first main-flow statement on a source line: where a pointer set before any run (or after
        /// one) can go. Null when the line has none. Needs no Execution.
        /// </summary>
        public static Statement MainStatementAtLine(CompiledScript program, int line)
        {
            if (program?.script == null) return null;
            ScriptIndex ix = new(program.script);
            if (!ix.byLine.TryGetValue(line, out List<Statement> list)) return null;
            foreach (Statement s in list)
                if (ix.RootOf(s) == null) return s;
            return null;
        }

        /// <summary>
        /// The first statement on a source line that a pointer can move to: one of the main flow, or one
        /// inside the block of a fork whose task is running. Null otherwise.
        /// </summary>
        public Statement StatementAtLine(int line)
        {
            ScriptIndex ix = new(Program.script);
            if (!ix.byLine.TryGetValue(line, out List<Statement> list)) return null;
            bool running = Status == ExecutionStatus.Running;
            foreach (Statement s in list)
            {
                Block root = ix.RootOf(s);
                if (running ? FlowOf(root) != null : root == null) return s;
            }
            return null;
        }

        /// <summary>A new variable above the pointer gets its initializer's value now (the spec's proposal), or default(T) if that fails.</summary>
        object InitialValue(ScriptIndex ix, VariableSymbol v)
        {
            if (!ix.declarationOf.TryGetValue(v, out VariableDeclaration d)) return RuntimeValues.Default(v.type);
            if (d.isRef)
            {
                refs.TryGetValue(v.name, out object obj);
                return RuntimeValues.Fits(obj, v.type, out object fitted) ? fitted : null;
            }
            // No initializer, or a fork: no task is started by an edit.
            Func<Execution, object> initial = Program.CodeOf(d)?.initial;
            if (initial == null) return RuntimeValues.Default(v.type);
            try
            {
                return initial(this);
            }
            catch (Exception)
            {
                return RuntimeValues.Default(v.type);
            }
        }

        /// <summary>Old statements after <paramref name="s"/> in execution order: later siblings (and their insides), then the loop to come back to, then after the enclosing block.</summary>
        static IEnumerable<Statement> NextInOrder(ScriptIndex ix, Statement s)
        {
            for (int guard = 0; guard < 10_000 && ix.loc.TryGetValue(s, out ScriptIndex.Location l); guard++)
            {
                if (l.role != ScriptIndex.Role.InList)
                {
                    // A for loop's initializer or step: the loop's condition comes next, then what follows the loop.
                    yield return l.loop;
                    s = l.loop;
                    continue;
                }
                for (int i = l.index + 1; i < l.list.Count; i++)
                    foreach (Statement t in WithInsides(ix, l.list[i]))
                        yield return t;
                if (l.block == null || ix.forkBodies.Contains(l.block)) yield break;
                Statement owner = ix.blockOwner[l.block];
                if (owner is ForStatement loop)
                {
                    if (loop.step != null) yield return loop.step;
                    yield return loop;
                }
                else if (owner is WhileStatement)
                {
                    yield return owner;
                }
                s = owner; // then what follows the if / loop
            }
        }

        static IEnumerable<Statement> WithInsides(ScriptIndex ix, Statement s)
        {
            yield return s;
            switch (s)
            {
                case IfStatement f:
                    foreach (IfBranch b in f.branches)
                        foreach (Statement t in b.body.statements)
                        foreach (Statement u in WithInsides(ix, t))
                            yield return u;
                    if (f.@else != null)
                        foreach (Statement t in f.@else.statements)
                        foreach (Statement u in WithInsides(ix, t))
                            yield return u;
                    break;
                case WhileStatement w:
                    foreach (Statement t in w.body.statements)
                    foreach (Statement u in WithInsides(ix, t))
                        yield return u;
                    break;
                case ForStatement loop:
                    foreach (Statement t in loop.body.statements)
                    foreach (Statement u in WithInsides(ix, t))
                        yield return u;
                    break;
            }
        }

        /// <summary>
        /// The frames, outermost first, that put a flow at <paramref name="target"/> (or right after it).
        /// Null when the target is not inside <paramref name="root"/>.
        /// </summary>
        List<Frame> BuildFrames(Flow flow, ScriptIndex ix, Statement target, bool after, Block root)
        {
            List<Frame> inner = new();
            ScriptIndex.Location loc = ix.loc[target];
            int index;
            if (loc.role != ScriptIndex.Role.InList)
            {
                ForFrame ff = flow.ForFrame(Program.CodeOf(loc.loop));
                ff.phase = after ? LoopPhase.Condition : loc.role == ScriptIndex.Role.ForInit ? LoopPhase.Initializer : LoopPhase.Step;
                inner.Add(ff);
                index = loc.index + 1;
            }
            else if (target is WhileStatement w && !after)
            {
                inner.Add(flow.WhileFrame(Program.CodeOf(w)));
                index = loc.index + 1;
            }
            else if (target is ForStatement f && !after)
            {
                ForFrame ff = flow.ForFrame(Program.CodeOf(f));
                ff.phase = LoopPhase.Condition;
                inner.Add(ff);
                index = loc.index + 1;
            }
            else
            {
                index = loc.index + (after ? 1 : 0);
            }

            for (int guard = 0; guard < 10_000; guard++)
            {
                Block block = loc.block;
                BlockFrame bf = flow.BlockFrame(block == null ? Program.root : Program.blocks[block]);
                bf.index = index;
                inner.Add(bf);
                if (block == root) break;
                if (block == null || ix.forkBodies.Contains(block)) return null;
                Statement owner = ix.blockOwner[block];
                if (owner is WhileStatement ow)
                {
                    WhileFrame wf = flow.WhileFrame(Program.CodeOf(ow));
                    wf.phase = LoopPhase.Body;
                    inner.Add(wf);
                }
                else if (owner is ForStatement of)
                {
                    ForFrame ff = flow.ForFrame(Program.CodeOf(of));
                    ff.phase = LoopPhase.Body;
                    inner.Add(ff);
                }
                loc = ix.loc[owner];
                index = loc.index + 1;
            }
            inner.Reverse();
            return inner;
        }
    }
}
