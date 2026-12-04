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
            public List<Statement> List;
            /// <summary>The block, or null for the script's top level.</summary>
            public Block Block;
            public int Index;
            public Role Role;
            /// <summary>For ForInit / ForStep: the loop.</summary>
            public ForStatement Loop;
        }

        public readonly Dictionary<Statement, Location> Loc = new Dictionary<Statement, Location>();
        /// <summary>The if / while / for that owns a block, or the statement holding the fork of a fork block.</summary>
        public readonly Dictionary<Block, Statement> BlockOwner = new Dictionary<Block, Statement>();
        public readonly HashSet<Block> ForkBodies = new HashSet<Block>();
        public readonly Dictionary<int, List<Statement>> ByLine = new Dictionary<int, List<Statement>>();
        public readonly Dictionary<VariableSymbol, VariableDeclaration> DeclarationOf = new Dictionary<VariableSymbol, VariableDeclaration>();

        public ScriptIndex(Script script)
        {
            Visit(script.Statements, null);
        }

        void Add(Statement s, Location l)
        {
            Loc[s] = l;
            if (!ByLine.TryGetValue(s.Span.Line, out List<Statement> list)) ByLine[s.Span.Line] = list = new List<Statement>();
            list.Add(s);
            if (s is VariableDeclaration d && d.Symbol != null) DeclarationOf[d.Symbol] = d;
        }

        void Visit(List<Statement> list, Block block)
        {
            for (int i = 0; i < list.Count; i++)
            {
                Statement s = list[i];
                Add(s, new Location { List = list, Block = block, Index = i });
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
                        if (loop.Initializer != null) Add(loop.Initializer, new Location { List = list, Block = block, Index = i, Role = Role.ForInit, Loop = loop });
                        if (loop.Step != null) Add(loop.Step, new Location { List = list, Block = block, Index = i, Role = Role.ForStep, Loop = loop });
                        Child(s, loop.Body);
                        break;
                    default:
                        ForkExpression fork = ForkOf(s);
                        if (fork?.Body != null)
                        {
                            ForkBodies.Add(fork.Body);
                            Child(s, fork.Body);
                        }
                        break;
                }
            }
        }

        void Child(Statement owner, Block body)
        {
            if (body == null) return;
            BlockOwner[body] = owner;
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
            for (int guard = 0; guard < 10_000 && Loc.TryGetValue(s, out Location l); guard++)
            {
                Statement owner = l.Role == Role.InList ? null : l.Loop;
                if (owner != null)
                {
                    s = owner;
                    continue;
                }
                if (l.Block == null) return null;
                if (ForkBodies.Contains(l.Block)) return l.Block;
                s = BlockOwner[l.Block];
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
            if (Program.Source == null || newProgram.Source == null) return false;
            // Not running: no pointer to move, only the values (an instance keeps them across edits too).
            if (Status != ExecutionStatus.Running)
            {
                ParkValues();
                Main.Clear();
                _tasks.Clear();
            }

            try
            {
                RemapInto(newProgram);
            }
            catch (Exception e)
            {
                Fail(new TinyRuntimeException(new TextSpan(0, 0, 1, 1), "The run could not follow the edit: " + e.Message), new TextSpan(0, 0, 1, 1));
            }
            return true;
        }

        void RemapInto(CompiledScript next)
        {
            CompiledScript old = Program;
            var oldIx = new ScriptIndex(old.Script);
            var newIx = new ScriptIndex(next.Script);
            string[] oldLines = LineMap.Lines(old.Source), newLines = LineMap.Lines(next.Source);
            int[] lineMap = LineMap.Map(oldLines, newLines, out bool[] identical);
            Dictionary<VariableSymbol, VariableSymbol> symbols = MapSymbols(old, next);

            Statement MapStatement(Statement s)
            {
                int line = s.Span.Line;
                if (line <= 0 || line >= lineMap.Length || lineMap[line] == 0) return null;
                if (!oldIx.ByLine.TryGetValue(line, out List<Statement> before)) return null;
                if (!newIx.ByLine.TryGetValue(lineMap[line], out List<Statement> after)) return null;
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
            for (int i = 0; i < next.InputRows.Count; i++)
                if (!_values.ContainsKey(next.Inputs[i])) _values[next.Inputs[i]] = RowDefaultSafe(next.InputRows[i]);
            for (int i = 0; i < next.OutputRows.Count; i++)
                if (!_values.ContainsKey(next.Outputs[i])) _values[next.Outputs[i]] = RowDefaultSafe(next.OutputRows[i]);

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
            RemapFlow(Main, null, oldIx, newIx, MapStatement, Identical, symbols);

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

                Flow flow = task.Flow;
                flow.Vars = Translate(flow.Vars, symbols);
                flow.Captured = Translate(flow.Captured, symbols);
                RemapFlow(flow, fork.Body, oldIx, newIx, MapStatement, Identical, symbols);
            }

            foreach (Flow flow in Flows())
            {
                _current = flow;
                try { Settle(flow); }
                finally { _current = Main; }
                // The breakpoint a flow stopped at (or the line it last ran) moves with its line.
                flow.HeldLine = flow.HeldLine > 0 && flow.HeldLine < lineMap.Length ? lineMap[flow.HeldLine] : 0;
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
            for (int i = 0; i < old.Inputs.Count && i < next.Inputs.Count; i++)
                if (old.Inputs[i].Type == next.Inputs[i].Type) map[old.Inputs[i]] = next.Inputs[i];
            for (int i = 0; i < old.Outputs.Count && i < next.Outputs.Count; i++)
                if (old.Outputs[i].Type == next.Outputs[i].Type) map[old.Outputs[i]] = next.Outputs[i];

            var byName = new Dictionary<string, List<VariableSymbol>>();
            foreach (VariableSymbol v in next.Variables)
            {
                if (v.Kind != VariableKind.Local) continue;
                if (!byName.TryGetValue(v.Name, out List<VariableSymbol> list)) byName[v.Name] = list = new List<VariableSymbol>();
                list.Add(v);
            }
            foreach (VariableSymbol v in old.Variables)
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
                if (mapped != null && newIx.Loc.ContainsKey(mapped) && newIx.RootOf(mapped) == root)
                {
                    target = mapped;
                    if (wait != null && identical(oldTarget) && mapped is ExpressionStatement es && es.Expression is CallExpression call &&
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
                        if (m != null && newIx.Loc.ContainsKey(m) && newIx.RootOf(m) == root)
                        {
                            target = m;
                            break;
                        }
                    }
                }
            }

            List<Frame> frames = target != null ? BuildFrames(newIx, target, after, root) : null;
            flow.ReplaceFrames(frames ?? new List<Frame>());
            if (frames == null)
            {
                flow.Wait = null;
                if (flow.Vars != null) flow.Vars.Clear();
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
            Dictionary<VariableSymbol, object> store = flow.Vars ?? _values;
            var keep = new HashSet<VariableSymbol>();
            // Variables of the frames on the new path: keep, initialize (declared above the pointer) or default.
            _current = flow;
            try
            {
                foreach (Frame f in frames)
                {
                    int executedBelow = f is BlockFrame bf ? bf.Index : -1;
                    foreach (VariableSymbol v in f.Locals)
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
                        if (f is ForFrame ff) declaredAbove = ff.Phase != LoopPhase.Initializer;
                        else declaredAbove = newIx.DeclarationOf.TryGetValue(v, out VariableDeclaration d) &&
                                             newIx.Loc.TryGetValue(d, out ScriptIndex.Location dl) && dl.Index < executedBelow;
                        store[v] = declaredAbove ? InitialValue(newIx, v) : RuntimeValues.Default(v.Type);
                        _shown[v] = store[v];
                    }
                }
            }
            finally
            {
                _current = Main;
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
            var ix = new ScriptIndex(Program.Script);
            if (!ix.Loc.ContainsKey(target)) return false;
            Block root = ix.RootOf(target);
            if (Status != ExecutionStatus.Running)
            {
                // No run: a pointer set by hand starts one, paused (debug, with the [In] rows' defaults), at
                // the target. Only the main pointer can be set so; a fork block has no task yet.
                if (root != null) return false;
                StartDebug();
                if (Status != ExecutionStatus.Running) return false;
                IsPaused = true;
                if (Main.CurrentStatement == target) return true;
            }
            Flow flow = FlowOf(root);
            if (flow == null || (flow.Wait == null && flow.CurrentStatement == target)) return false;
            List<Frame> frames = BuildFrames(ix, target, false, root);
            if (frames == null) return false;
            flow.Wait = null;
            flow.ReplaceFrames(frames);
            // Continuing from here doesn't stop at a breakpoint on this very line.
            flow.HeldLine = target.Span.Line;
            BreakpointLine = 0;
            FillFrameVariables(flow, frames, ix);
            UpdateStatus();
            return true;
        }

        /// <summary>The main flow (root null), or the flow of the running task of the fork block <paramref name="root"/>, or null.</summary>
        Flow FlowOf(Block root)
        {
            if (root == null) return Main;
            foreach (ForkTask t in _tasks)
                if (t.Fork.Body == root && t.IsRunning) return t.Flow;
            return null;
        }

        /// <summary>
        /// The first main-flow statement on a source line: where a pointer set before any run (or after
        /// one) can go. Null when the line has none. Needs no Execution.
        /// </summary>
        public static Statement MainStatementAtLine(CompiledScript program, int line)
        {
            if (program?.Script == null) return null;
            var ix = new ScriptIndex(program.Script);
            if (!ix.ByLine.TryGetValue(line, out List<Statement> list)) return null;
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
            var ix = new ScriptIndex(Program.Script);
            if (!ix.ByLine.TryGetValue(line, out List<Statement> list)) return null;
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
            if (!ix.DeclarationOf.TryGetValue(v, out VariableDeclaration d) || d.Initializer == null) return RuntimeValues.Default(v.Type);
            try
            {
                switch (d.Initializer)
                {
                    case RefExpression _:
                        Refs.TryGetValue(v.Name, out object obj);
                        return RuntimeValues.Fits(obj, v.Type, out object fitted) ? fitted : null;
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
            for (int guard = 0; guard < 10_000 && ix.Loc.TryGetValue(s, out ScriptIndex.Location l); guard++)
            {
                if (l.Role != ScriptIndex.Role.InList)
                {
                    // A for loop's initializer or step: the loop's condition comes next, then what follows the loop.
                    yield return l.Loop;
                    s = l.Loop;
                    continue;
                }
                for (int i = l.Index + 1; i < l.List.Count; i++)
                    foreach (Statement t in WithInsides(ix, l.List[i]))
                        yield return t;
                if (l.Block == null || ix.ForkBodies.Contains(l.Block)) yield break;
                Statement owner = ix.BlockOwner[l.Block];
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
            ScriptIndex.Location loc = ix.Loc[target];
            int index;
            if (loc.Role != ScriptIndex.Role.InList)
            {
                ForStatement loop = loc.Loop;
                var ff = new ForFrame(loop, Program.LocalsOf(loop))
                {
                    Phase = after ? LoopPhase.Condition : loc.Role == ScriptIndex.Role.ForInit ? LoopPhase.Initializer : LoopPhase.Step,
                };
                inner.Add(ff);
                index = loc.Index + 1;
            }
            else if (target is WhileStatement w && !after)
            {
                inner.Add(new WhileFrame(w) { Phase = LoopPhase.Condition });
                index = loc.Index + 1;
            }
            else if (target is ForStatement f && !after)
            {
                inner.Add(new ForFrame(f, Program.LocalsOf(f)) { Phase = LoopPhase.Condition });
                index = loc.Index + 1;
            }
            else
            {
                index = loc.Index + (after ? 1 : 0);
            }

            for (int guard = 0; guard < 10_000; guard++)
            {
                Block block = loc.Block;
                inner.Add(block == null
                    ? new BlockFrame(null, Program.Script.Statements, Program.RootLocals) { Index = index }
                    : new BlockFrame(block, block.Statements, Program.LocalsOf(block)) { Index = index });
                if (block == root) break;
                if (block == null || ix.ForkBodies.Contains(block)) return null;
                Statement owner = ix.BlockOwner[block];
                if (owner is WhileStatement ow) inner.Add(new WhileFrame(ow) { Phase = LoopPhase.Body });
                else if (owner is ForStatement of) inner.Add(new ForFrame(of, Program.LocalsOf(of)) { Phase = LoopPhase.Body });
                loc = ix.Loc[owner];
                index = loc.Index + 1;
            }
            inner.Reverse();
            return inner;
        }
    }
}
