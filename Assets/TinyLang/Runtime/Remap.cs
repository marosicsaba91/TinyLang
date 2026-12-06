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
            Visit(script.Statements, null);
        }

        void Add(Statement s, Location l)
        {
            loc[s] = l;
            if (!byLine.TryGetValue(s.Span.Line, out List<Statement> list)) byLine[s.Span.Line] = list = [];
            list.Add(s);
            if (s is VariableDeclaration d && d.Symbol != null) declarationOf[d.Symbol] = d;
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
                        foreach (IfBranch b in f.Branches) Child(s, b.Body);
                        if (f.Else != null) Child(s, f.Else);
                        break;
                    case WhileStatement w:
                        Child(s, w.Body);
                        break;
                    case ForStatement loop:
                        if (loop.Initializer != null) Add(loop.Initializer, new()
                            { list = list, block = block, index = i, role = Role.ForInit, loop = loop });
                        if (loop.Step != null) Add(loop.Step, new()
                            { list = list, block = block, index = i, role = Role.ForStep, loop = loop });
                        Child(s, loop.Body);
                        break;
                    default:
                        ForkExpression fork = ForkOf(s);
                        if (fork?.Body != null)
                        {
                            forkBodies.Add(fork.Body);
                            Child(s, fork.Body);
                        }
                        break;
                }
            }
        }

        void Child(Statement owner, Block body)
        {
            if (body == null) return;
            blockOwner[body] = owner;
            Visit(body.Statements, body);
        }

        public static ForkExpression ForkOf(Statement s)
        {
            switch (s)
            {
                case VariableDeclaration d: return d.Initializer as ForkExpression;
                case Assignment a: return a.Value as ForkExpression;
                case ExpressionStatement e: return e.Expression as ForkExpression;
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
            var oldIx = new ScriptIndex(old.script);
            var newIx = new ScriptIndex(next.script);
            string[] oldLines = LineMap.Lines(old.source), newLines = LineMap.Lines(next.source);
            int[] lineMap = LineMap.Map(oldLines, newLines, out bool[] identical);
            Dictionary<VariableSymbol, VariableSymbol> symbols = MapSymbols(old, next);

            Statement MapStatement(Statement s)
            {
                int line = s.Span.Line;
                if (line <= 0 || line >= lineMap.Length || lineMap[line] == 0) return null;
                if (!oldIx.byLine.TryGetValue(line, out List<Statement> before)) return null;
                if (!newIx.byLine.TryGetValue(lineMap[line], out List<Statement> after)) return null;
                int k = before.IndexOf(s);
                return k >= 0 && k < after.Count ? after[k] : after[0];
            }

            bool Identical(Statement s) => s.Span.Line > 0 && s.Span.Line < identical.Length && identical[s.Span.Line];

            var oldValues = new Dictionary<VariableSymbol, object>(_values);
            Program = next;
            _values.Clear();

            // Header rows (by position) and the shared top-level values.
            foreach (KeyValuePair<VariableSymbol, object> kv in oldValues)
                if (symbols.TryGetValue(kv.Key, out VariableSymbol to)) _values[to] = kv.Value;
            for (int i = 0; i < next.inputRows.Count; i++)
                if (!_values.ContainsKey(next.inputs[i])) _values[next.inputs[i]] = RowDefaultSafe(next.inputRows[i]);
            for (int i = 0; i < next.outputRows.Count; i++)
                if (!_values.ContainsKey(next.outputs[i])) _values[next.outputs[i]] = RowDefaultSafe(next.outputRows[i]);

            var shown = new Dictionary<VariableSymbol, object>();
            foreach (KeyValuePair<VariableSymbol, object> kv in _shown)
                if (symbols.TryGetValue(kv.Key, out VariableSymbol to)) shown[to] = kv.Value;
            _shown.Clear();
            foreach (KeyValuePair<VariableSymbol, object> kv in shown) _shown[kv.Key] = kv.Value;

            var kept = new Dictionary<VariableSymbol, object>();
            foreach (KeyValuePair<VariableSymbol, object> kv in _kept)
                if (symbols.TryGetValue(kv.Key, out VariableSymbol to)) kept[to] = kv.Value;
            _kept.Clear();
            foreach (KeyValuePair<VariableSymbol, object> kv in kept) _kept[kv.Key] = kv.Value;

            // The main flow.
            RemapFlow(main, null, oldIx, newIx, MapStatement, Identical, symbols);

            // Tasks.
            foreach (ForkTask task in _tasks)
            {
                if (!task.IsRunning) continue;
                Statement forkStatement = MapStatement(task.ForkStatement);
                ForkExpression fork = forkStatement != null ? ScriptIndex.ForkOf(forkStatement) : null;
                if (fork == null || fork.Body == null)
                {
                    task.Stop();
                    continue;
                }
                task.ForkStatement = forkStatement;
                task.Fork = fork;

                Flow flow = task.flow;
                flow.vars = Translate(flow.vars, symbols);
                flow.captured = Translate(flow.captured, symbols);
                RemapFlow(flow, fork.Body, oldIx, newIx, MapStatement, Identical, symbols);
            }

            foreach (Flow flow in Flows())
            {
                Current = flow;
                try { Settle(flow); }
                finally { Current = main; }
                // The breakpoint a flow stopped at (or the line it last ran) moves with its line.
                flow.heldLine = flow.heldLine > 0 && flow.heldLine < lineMap.Length ? lineMap[flow.heldLine] : 0;
            }
            if (BreakpointLine > 0) BreakpointLine = BreakpointLine < lineMap.Length ? lineMap[BreakpointLine] : 0;
            UpdateStatus();
        }

        object RowDefaultSafe(HeaderRow row)
        {
            try { return RowDefault(row); }
            catch (Exception) { return RuntimeValues.Default(row.Symbol.Type); }
        }

        static Dictionary<VariableSymbol, object> Translate(Dictionary<VariableSymbol, object> store, Dictionary<VariableSymbol, VariableSymbol> symbols)
        {
            if (store == null) return null;
            var result = new Dictionary<VariableSymbol, object>();
            foreach (KeyValuePair<VariableSymbol, object> kv in store)
                if (symbols.TryGetValue(kv.Key, out VariableSymbol to)) result[to] = kv.Value;
            return result;
        }

        /// <summary>Old variable → new variable: rows by position and type; others by name and type (and scope depth when the name repeats).</summary>
        static Dictionary<VariableSymbol, VariableSymbol> MapSymbols(CompiledScript old, CompiledScript next)
        {
            var map = new Dictionary<VariableSymbol, VariableSymbol>();
            for (int i = 0; i < old.inputs.Count && i < next.inputs.Count; i++)
                if (old.inputs[i].Type == next.inputs[i].Type) map[old.inputs[i]] = next.inputs[i];
            for (int i = 0; i < old.outputs.Count && i < next.outputs.Count; i++)
                if (old.outputs[i].Type == next.outputs[i].Type) map[old.outputs[i]] = next.outputs[i];

            var byName = new Dictionary<string, List<VariableSymbol>>();
            foreach (VariableSymbol v in next.variables)
            {
                if (v.Kind != VariableKind.Local) continue;
                if (!byName.TryGetValue(v.Name, out List<VariableSymbol> list)) byName[v.Name] = list = [];
                list.Add(v);
            }
            foreach (VariableSymbol v in old.variables)
            {
                if (v.Kind != VariableKind.Local || !byName.TryGetValue(v.Name, out List<VariableSymbol> candidates)) continue;
                VariableSymbol match = null;
                int matches = 0;
                foreach (VariableSymbol c in candidates)
                    if (c.Type == v.Type && c.ScopeDepth == v.ScopeDepth) { match = c; matches++; }
                if (matches != 1)
                {
                    match = null;
                    matches = 0;
                    foreach (VariableSymbol c in candidates)
                        if (c.Type == v.Type) { match = c; matches++; }
                }
                if (matches == 1) map[v] = match;
            }
            return map;
        }

        /// <summary>Rebuilds one flow's frames on the new code, and its variables.</summary>
        void RemapFlow(Flow flow, Block root, ScriptIndex oldIx, ScriptIndex newIx,
            Func<Statement, Statement> mapStatement, Func<Statement, bool> identical, Dictionary<VariableSymbol, VariableSymbol> symbols)
        {
            if (flow.IsFinished && flow.Wait == null) return;

            ActiveWait wait = flow.Wait;
            Statement oldTarget = wait != null ? wait.Statement : flow.CurrentStatement;
            Statement target = null;
            bool after = false;

            if (oldTarget != null)
            {
                Statement mapped = mapStatement(oldTarget);
                if (mapped != null && newIx.loc.ContainsKey(mapped) && newIx.RootOf(mapped) == root)
                {
                    target = mapped;
                    if (wait != null && identical(oldTarget) && mapped.WaitCall is CallExpression call &&
                        call.Function == wait.Call.Function)
                    {
                        // The wait's line is unchanged: it keeps waiting where it was.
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

            List<Frame> frames = target != null ? BuildFrames(newIx, target, after, root) : null;
            flow.ReplaceFrames(frames ?? []);
            if (frames == null)
            {
                flow.Wait = null;
                if (flow.vars != null) flow.vars.Clear();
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
            Dictionary<VariableSymbol, object> store = flow.vars ?? _values;
            var keep = new HashSet<VariableSymbol>();
            // Variables of the frames on the new path: keep, initialize (declared above the pointer) or default.
            Current = flow;
            try
            {
                foreach (Frame f in frames)
                {
                    int executedBelow = f is BlockFrame bf ? bf.index : -1;
                    foreach (VariableSymbol v in f.locals)
                    {
                        keep.Add(v);
                        if (store.ContainsKey(v)) continue;
                        // A value kept from the block's last end comes back, like on a normal entry.
                        if (_kept.TryGetValue(v, out object kept))
                        {
                            store[v] = kept;
                            continue;
                        }
                        bool declaredAbove;
                        if (f is ForFrame ff) declaredAbove = ff.phase != LoopPhase.Initializer;
                        else declaredAbove = newIx.declarationOf.TryGetValue(v, out VariableDeclaration d) &&
                                             newIx.loc.TryGetValue(d, out ScriptIndex.Location dl) && dl.index < executedBelow;
                        store[v] = declaredAbove ? InitialValue(newIx, v) : RuntimeValues.Default(v.Type);
                        _shown[v] = store[v];
                    }
                }
            }
            finally
            {
                Current = main;
            }

            // Drop what is no longer in scope (the main flow keeps the header rows).
            var drop = new List<VariableSymbol>();
            foreach (VariableSymbol v in store.Keys)
                if (!keep.Contains(v) && v.Kind == VariableKind.Local) drop.Add(v);
            foreach (VariableSymbol v in drop)
            {
                _kept[v] = store[v];
                store.Remove(v);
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
            var ix = new ScriptIndex(Program.script);
            if (!ix.loc.ContainsKey(target)) return false;
            Block root = ix.RootOf(target);
            if (Status != ExecutionStatus.Running)
            {
                // No run: a pointer set by hand starts one, paused (debug, with the [In] rows' defaults), at
                // the target. Only the main pointer can be set so; a fork block has no task yet.
                if (root != null) return false;
                StartDebug();
                if (Status != ExecutionStatus.Running) return false;
                IsPaused = true;
                if (main.CurrentStatement == target) return true;
            }
            Flow flow = FlowOf(root);
            if (flow == null || (flow.Wait == null && flow.CurrentStatement == target)) return false;
            List<Frame> frames = BuildFrames(ix, target, false, root);
            if (frames == null) return false;
            flow.Wait = null;
            flow.ReplaceFrames(frames);
            // Continuing from here doesn't stop at a breakpoint on this very line.
            flow.heldLine = target.Span.Line;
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
                if (t.Fork.Body == root && t.IsRunning) return t.flow;
            return null;
        }

        /// <summary>
        /// The first main-flow statement on a source line: where a pointer set before any run (or after
        /// one) can go. Null when the line has none. Needs no Execution.
        /// </summary>
        public static Statement MainStatementAtLine(CompiledScript program, int line)
        {
            if (program?.script == null) return null;
            var ix = new ScriptIndex(program.script);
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
            var ix = new ScriptIndex(Program.script);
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
            if (!ix.declarationOf.TryGetValue(v, out VariableDeclaration d)) return RuntimeValues.Default(v.Type);
            if (d.IsRef)
            {
                refs.TryGetValue(v.Name, out object obj);
                return RuntimeValues.Fits(obj, v.Type, out object fitted) ? fitted : null;
            }
            if (d.Initializer == null) return RuntimeValues.Default(v.Type);
            try
            {
                switch (d.Initializer)
                {
                    case ForkExpression _:
                        return null; // no task is started by an edit
                    default:
                        return Evaluate(d.Initializer);
                }
            }
            catch (Exception)
            {
                return RuntimeValues.Default(v.Type);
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
                    if (loop.Step != null) yield return loop.Step;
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
                    foreach (IfBranch b in f.Branches)
                        foreach (Statement t in b.Body.Statements)
                        foreach (Statement u in WithInsides(ix, t))
                            yield return u;
                    if (f.Else != null)
                        foreach (Statement t in f.Else.Statements)
                        foreach (Statement u in WithInsides(ix, t))
                            yield return u;
                    break;
                case WhileStatement w:
                    foreach (Statement t in w.Body.Statements)
                    foreach (Statement u in WithInsides(ix, t))
                        yield return u;
                    break;
                case ForStatement loop:
                    foreach (Statement t in loop.Body.Statements)
                    foreach (Statement u in WithInsides(ix, t))
                        yield return u;
                    break;
            }
        }

        /// <summary>
        /// The frames, outermost first, that put a flow at <paramref name="target"/> (or right after it).
        /// Null when the target is not inside <paramref name="root"/>.
        /// </summary>
        List<Frame> BuildFrames(ScriptIndex ix, Statement target, bool after, Block root)
        {
            var inner = new List<Frame>();
            ScriptIndex.Location loc = ix.loc[target];
            int index;
            if (loc.role != ScriptIndex.Role.InList)
            {
                ForStatement loop = loc.loop;
                var ff = new ForFrame(loop, Program.LocalsOf(loop))
                {
                    phase = after ? LoopPhase.Condition : loc.role == ScriptIndex.Role.ForInit ? LoopPhase.Initializer : LoopPhase.Step,
                };
                inner.Add(ff);
                index = loc.index + 1;
            }
            else if (target is WhileStatement w && !after)
            {
                inner.Add(new WhileFrame(w) { phase = LoopPhase.Condition });
                index = loc.index + 1;
            }
            else if (target is ForStatement f && !after)
            {
                inner.Add(new ForFrame(f, Program.LocalsOf(f)) { phase = LoopPhase.Condition });
                index = loc.index + 1;
            }
            else
            {
                index = loc.index + (after ? 1 : 0);
            }

            for (int guard = 0; guard < 10_000; guard++)
            {
                Block block = loc.block;
                inner.Add(block == null
                    ? new BlockFrame(null, Program.script.Statements, Program.rootLocals) { index = index }
                    : new BlockFrame(block, block.Statements, Program.LocalsOf(block)) { index = index });
                if (block == root) break;
                if (block == null || ix.forkBodies.Contains(block)) return null;
                Statement owner = ix.blockOwner[block];
                if (owner is WhileStatement ow) inner.Add(new WhileFrame(ow) { phase = LoopPhase.Body });
                else if (owner is ForStatement of) inner.Add(new ForFrame(of, Program.LocalsOf(of)) { phase = LoopPhase.Body });
                loc = ix.loc[owner];
                index = loc.index + 1;
            }
            inner.Reverse();
            return inner;
        }
    }
}
