using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Tiny.Compiler
{
    public enum ScriptKind
    {
        /// <summary>TinyMethod: runs to completion in one call. Waits and fork are compile errors.</summary>
        Method,
        /// <summary>TinyCoroutine: runs over frames. Waits and fork are allowed.</summary>
        Coroutine,
        /// <summary>TinyObservable: a method without inputs, run again when its links change. Waits, fork and changing its links are compile errors.</summary>
        Observable,
        /// <summary>TinyEvent: a coroutine without inputs that starts over when it ends; 'invoke' publishes its outputs. Every path must wait.</summary>
        Event,
    }

    public static class ScriptKinds
    {
        /// <summary>Coroutine and Event: they may wait and fork.</summary>
        public static bool RunsOverTime(this ScriptKind kind) => kind == ScriptKind.Coroutine || kind == ScriptKind.Event;
    }

    public sealed class CompileOptions
    {
        public ScriptKind Kind = ScriptKind.Method;
        /// <summary>When set, the in rows must have exactly these types, by position.</summary>
        public IReadOnlyList<TinyType> ExpectedInputs;
        /// <summary>When set, the out rows must have exactly these types, by position.</summary>
        public IReadOnlyList<TinyType> ExpectedOutputs;
        /// <summary>The C# names of the expected inputs / outputs (null where one has none), for the signature errors.</summary>
        public IReadOnlyList<string> ExpectedInputNames, ExpectedOutputNames;
        /// <summary>Warn about local variables whose value is never read.</summary>
        public bool WarnUnusedVariables = true;
    }

    /// <summary>
    /// Resolves names and types and fills the bound fields of the syntax tree. Checks
    /// declare-before-use, no shadowing (of globals, types or outer variables), block scoping,
    /// coroutine-only waits / fork / blocking calls, and type mismatches.
    /// </summary>
    public sealed class TypeChecker
    {
        sealed class Scope
        {
            public readonly Scope Parent;
            public readonly int Depth;
            public readonly Dictionary<string, VariableSymbol> Variables = new();
            public readonly List<VariableSymbol> InOrder = new();

            public Scope(Scope parent)
            {
                Parent = parent;
                Depth = parent == null ? 0 : parent.Depth + 1;
            }
        }

        readonly LanguageSchema _schema;
        readonly CompileOptions _options;
        readonly DiagnosticBag _diagnostics;
        readonly HashSet<string> _allDeclaredNames = new();
        readonly HashSet<string> _endedScopeNames = new();
        // Names used where they were not visible: no "never used" warning on top of that error.
        readonly HashSet<string> _unresolvedNames = new();
        Scope _scope;
        int _suppressCoroutineErrors;

        // ---- Waits as values, and 'prog' ----
        // A wait (or blocking coroutine call) gives its overall progress, 0..1, and may be part of the
        // statement it is in: "prog = ((wait seconds 1) + i) / 7". That statement runs again on every
        // frame of the wait, so it may hold one wait only, and nothing else with a side effect.

        /// <summary>The statement whose value may hold a wait, or null where no wait may be.</summary>
        Statement _waitHost;
        /// <summary>The value of the tuple assignment being checked: the one place a function's several values may be.</summary>
        Expression _tupleValue;
        /// <summary>Why no wait may be here (when <see cref="_waitHost"/> is null).</summary>
        string _noWaitReason;
        /// <summary>The forks being checked, innermost last: a use of 'prog' belongs to the innermost.</summary>
        readonly List<ForkExpression> _forks = new();
        VariableSymbol _progress;
        VariableSymbol _subscribers;
        Script _script;
        /// <summary>The collections of the 'for … in' loops being checked: their bodies can't change them.</summary>
        readonly List<Expression> _iterated = new();
        /// <summary>The loops around the statement being checked, inside the innermost fork block (a fork block starts at 0).</summary>
        int _loops;
        /// <summary>The loop counts outside the fork blocks being checked, innermost last.</summary>
        readonly List<int> _loopsOutsideForks = new();

        /// <summary>The built-in float each flow (the main code and every fork) reports its progress in.</summary>
        public const string ProgressName = "prog";

        /// <summary>A TinyEvent's built-in read-only int: how many C# listeners it has.</summary>
        public const string SubscribersName = "subscribers";

        public readonly List<VariableSymbol> Inputs = new();
        public readonly List<VariableSymbol> Outputs = new();
        public readonly List<VariableSymbol> Refs = new();
        public readonly List<VariableSymbol> Variables = new();

        public TypeChecker(LanguageSchema schema, CompileOptions options, DiagnosticBag diagnostics)
        {
            _schema = schema;
            _options = options ?? new CompileOptions();
            _diagnostics = diagnostics;
        }

        bool IsCoroutine => _options.Kind.RunsOverTime();

        string OnlyOverTime(string subject) => _options.Kind == ScriptKind.Observable
            ? subject + " not allowed in a TinyObservable: it runs at once, whenever its links change"
            : subject + " only allowed in a TinyCoroutine";

        void Error(TextSpan span, string message) => _diagnostics.Error(span, message);

        // ---- Script -------------------------------------------------------------------------

        public void Check(Script script)
        {
            foreach (HeaderRow row in script.Header)
                if (row.Name != null) _allDeclaredNames.Add(row.Name.Text);
            CollectDeclaredNames(script.Statements);

            _script = script;
            _progress = new(ProgressName, TinyType.@float, VariableKind.Progress, new(0, 0, 1, 1), false, 0);
            script.Progress = _progress;
            if (_options.Kind == ScriptKind.Event)
            {
                _subscribers = new(SubscribersName, TinyType.@int, VariableKind.Subscribers, new(0, 0, 1, 1), false, 0) { IsReadOnly = true };
                script.Subscribers = _subscribers;
            }

            // A row is declared at its own line, like a local: a line above it can't use it yet.
            _scope = new(null);
            foreach (Statement s in script.Statements) CheckStatement(s);
            CheckSignature(script);
            PopScope();
            List<(ForkExpression fork, VariableSymbol task)> unjoined = CheckForkJoins(script.Statements);
            if (_options.Kind == ScriptKind.Event) ReportUnjoined(unjoined, "main code");
            Allocations.Check(script, _diagnostics);
            if (_options.Kind == ScriptKind.Event && !Waits(script.Statements, null))
                Error(script.Statements.Count > 0 ? script.Statements[^1].Span : new(0, 0, 1, 1),
                    "A TinyEvent starts its main code over after each pass, so every way through it must wait (a wait outside forks): here it can reach its end without one");
        }

        /// <summary>A TinyEvent waits for its forks explicitly: each needs a task variable that its block waits for (wait all) or stops before it ends.</summary>
        void ReportUnjoined(List<(ForkExpression fork, VariableSymbol task)> forks, string block)
        {
            foreach ((ForkExpression fork, VariableSymbol task) in forks)
            {
                TextSpan at = new(fork.Span.Start, 4, fork.Span.Line, fork.Span.Column);
                if (task == null)
                    Error(at, "A fork in a TinyEvent needs a task variable, so the " + block + " can wait for it (wait all) before it ends");
                else
                    Error(at, $"A TinyEvent's pass ends only when its forks have: wait for '{task.name}' (wait all) or stop it before the {block} ends");
            }
        }

        // ---- A TinyEvent waits on every way through it ---------------------------------------

        /// <summary>A loop being checked by <see cref="Waits"/>: a 'break' in it was reached without a wait.</summary>
        sealed class LoopExit
        {
            public bool breaksEarly;
        }

        /// <summary>
        /// True when every way through <paramref name="statements"/> that goes on after them has waited, in the
        /// main code itself (a wait in a fork doesn't count). A loop may run no round, except an endless one,
        /// which goes on only through a 'break'. A 'return' reached without a wait is an error here.
        /// </summary>
        bool Waits(List<Statement> statements, LoopExit loop)
        {
            foreach (Statement s in statements)
            {
                switch (s)
                {
                    case Statement w when w.WaitCall != null:
                        return true;
                    case IfStatement i:
                    {
                        bool all = i.Else != null && Waits(i.Else.Statements, loop);
                        foreach (IfBranch b in i.Branches) all &= b.Body != null && Waits(b.Body.Statements, loop);
                        if (all) return true;
                        break;
                    }
                    case WhileStatement w when w.Condition is LiteralExpression { Kind: LiteralKind.Bool, Value: true }:
                        if (EndlessLoopWaits(w.Body)) return true;
                        break;
                    case ForStatement f when f.Collection == null && f.Condition == null:
                        if (EndlessLoopWaits(f.Body)) return true;
                        break;
                    case WhileStatement w:
                        if (w.Body != null) Waits(w.Body.Statements, new());
                        break;
                    case ForStatement f:
                        if (f.Body != null) Waits(f.Body.Statements, new());
                        break;
                    case BreakStatement _:
                        if (loop != null) loop.breaksEarly = true;
                        return true;
                    case ContinueStatement _:
                        return true;
                    case ReturnStatement _:
                        Error(s.Span, "A TinyEvent starts over when its code ends, so every way to a 'return' must wait first");
                        return true;
                }
            }
            return false;
        }

        /// <summary>An endless loop goes on only through a 'break': true when none is reached without a wait.</summary>
        bool EndlessLoopWaits(Block body)
        {
            LoopExit exit = new();
            if (body != null) Waits(body.Statements, exit);
            return !exit.breaksEarly;
        }

        // ---- One instance per fork ---------------------------------------------------------------

        /// <summary>
        /// Every fork has at most one running instance (one pointer per fork block), so a fork inside a loop
        /// must have ended before the next iteration: later in the loop body (in the fork's block or an
        /// enclosing one) a 'wait all' / 'wait until' / stop must name its task variable. Returns the forks of
        /// <paramref name="statements"/> that are not joined yet (each with its task variable or null).
        /// </summary>
        /// <param name="enclosing">Forks of the same loop body that enclosing blocks (an if's) started and haven't joined yet.</param>
        List<(ForkExpression fork, VariableSymbol task)> CheckForkJoins(List<Statement> statements,
            List<(ForkExpression fork, VariableSymbol task)> enclosing = null)
        {
            var pending = new List<(ForkExpression fork, VariableSymbol task)>();
            // A join or stop in this block also ends the wait for an enclosing block's fork, here.
            var outer = enclosing == null ? new List<(ForkExpression fork, VariableSymbol task)>() : new(enclosing);
            foreach (Statement s in statements)
            {
                switch (s)
                {
                    case VariableDeclaration d when d.Initializer is ForkExpression f:
                        AddFork(pending, f, d.Symbol);
                        break;
                    case Assignment a when a.Value is ForkExpression f:
                        AddFork(pending, f, a.Symbol);
                        break;
                    case ExpressionStatement e when e.Expression is ForkExpression f:
                        AddFork(pending, f, null);
                        break;
                    case ExpressionStatement e when e.Expression is CallExpression call:
                        Unpend(p => p.task != null && Joins(call, p.task));
                        break;
                    case StopStatement st:
                        Unpend(p => p.task != null && st.Tasks.Exists(t => t is NameExpression n && n.Variable == p.task));
                        break;
                    case Statement w when w.WaitCall != null: // "prog = wait all t"
                        Unpend(p => p.task != null && Joins(w.WaitCall, p.task));
                        break;
                    case IfStatement i:
                    {
                        var open = new List<(ForkExpression fork, VariableSymbol task)>(pending);
                        open.AddRange(outer);
                        foreach (IfBranch b in i.Branches)
                            if (b.Body != null) pending.AddRange(CheckForkJoins(b.Body.Statements, open));
                        if (i.Else != null) pending.AddRange(CheckForkJoins(i.Else.Statements, open));
                        break;
                    }
                    case BreakStatement _:
                    case ContinueStatement _:
                        // Leaving the round here would skip the joins below it.
                        foreach ((ForkExpression _, VariableSymbol task) in pending.Concat(outer))
                            if (task != null)
                                Error(s.Span, $"'{(s is BreakStatement ? "break" : "continue")}' would leave the loop's round while the fork of '{task.name}' may still run: wait for it (wait all) or stop it before this line");
                        break;
                    case ReturnStatement _ when _options.Kind == ScriptKind.Event:
                        foreach ((ForkExpression _, VariableSymbol task) in pending.Concat(outer))
                            if (task != null)
                                Error(s.Span, $"'return' would end the TinyEvent's pass while the fork of '{task.name}' may still run: wait for it (wait all) or stop it before this line");
                        break;
                    case WhileStatement w:
                        if (w.Body != null) LoopBody(w.Body);
                        break;
                    case ForStatement fo:
                        if (fo.Body != null) LoopBody(fo.Body);
                        break;
                }
            }
            return pending;

            void Unpend(System.Predicate<(ForkExpression fork, VariableSymbol task)> joined)
            {
                pending.RemoveAll(joined);
                outer.RemoveAll(joined);
            }

            void LoopBody(Block body)
            {
                foreach ((ForkExpression fork, VariableSymbol task) in CheckForkJoins(body.Statements))
                {
                    var at = new TextSpan(fork.Span.Start, 4, fork.Span.Line, fork.Span.Column);
                    if (task == null)
                        Error(at, "A fork inside a loop needs a task variable, so the loop body can wait for it (wait all) or stop it before the next iteration: a fork runs only once at a time");
                    else
                        Error(at, $"A fork inside a loop must end before the next iteration: wait for '{task.name}' (wait all or wait until) or stop it later in the loop body");
                }
            }
        }

        void AddFork(List<(ForkExpression fork, VariableSymbol task)> pending, ForkExpression fork, VariableSymbol task)
        {
            // The fork block is its own flow: its loops are checked on their own, and nothing leaks out.
            if (fork.Body != null)
            {
                List<(ForkExpression fork, VariableSymbol task)> unjoined = CheckForkJoins(fork.Body.Statements);
                if (_options.Kind == ScriptKind.Event) ReportUnjoined(unjoined, "fork block");
            }
            pending.Add((fork, task));
        }

        /// <summary>wait all .., t, .., or wait until t / wait until t &amp; ...: the task has ended after this call.</summary>
        static bool Joins(CallExpression call, VariableSymbol task)
        {
            FunctionSymbol fn = call.Function;
            if (fn == null || !fn.isIntrinsic) return false;
            switch (fn.name)
            {
                case "all":
                    foreach (Expression arg in call.Arguments)
                        if (arg is NameExpression n && n.Variable == task) return true;
                    return false;
                case "until":
                    return call.Arguments.Count == 1 && ConjunctionNames(call.Arguments[0], task);
                default:
                    return false;
            }
        }

        static bool ConjunctionNames(Expression e, VariableSymbol task)
        {
            if (e is NameExpression n) return n.Variable == task;
            if (e is BinaryExpression b && b.Operator == BinaryOperator.And && b.OperatorFunction == null)
                return ConjunctionNames(b.Left, task) || ConjunctionNames(b.Right, task);
            return false;
        }

        void CollectDeclaredNames(List<Statement> statements)
        {
            foreach (Statement s in statements) CollectDeclaredNames(s);
        }

        void CollectDeclaredNames(Statement s)
        {
            switch (s)
            {
                case VariableDeclaration d:
                    _allDeclaredNames.Add(d.Name.Text);
                    if (d.Initializer is ForkExpression df && df.Body != null) CollectDeclaredNames(df.Body.Statements);
                    break;
                case Assignment a:
                    if (a.Value is ForkExpression af && af.Body != null) CollectDeclaredNames(af.Body.Statements);
                    break;
                case ExpressionStatement e:
                    if (e.Expression is ForkExpression ef && ef.Body != null) CollectDeclaredNames(ef.Body.Statements);
                    break;
                case IfStatement i:
                    foreach (IfBranch b in i.Branches) CollectDeclaredNames(b.Body.Statements);
                    if (i.Else != null) CollectDeclaredNames(i.Else.Statements);
                    break;
                case WhileStatement w:
                    CollectDeclaredNames(w.Body.Statements);
                    break;
                case ForStatement f:
                    if (f.Initializer != null) CollectDeclaredNames(f.Initializer);
                    if (f.KeyName != null) _allDeclaredNames.Add(f.KeyName.Text);
                    if (f.ValueName != null) _allDeclaredNames.Add(f.ValueName.Text);
                    if (f.Body != null) CollectDeclaredNames(f.Body.Statements);
                    break;
            }
        }

        void CheckHeaderRow(HeaderRow row)
        {
            TinyType type = ResolveType(row.TypeName);
            string side = row.IsOutput ? "out" : "in";
            Expression value = row.Default;
            if (value != null)
            {
                if (!IsDefaultLiteral(value))
                {
                    Error(value.Span, $"An {side} default must be a literal, such as 3, true, \"text\", (1, 2), [1, 2] or Element.Fire");
                    CheckExpression(value);
                }
                else
                {
                    CheckExpression(value);
                    Convert(value, type);
                }
            }

            VariableSymbol v = Declare(row.Name, type, row.IsOutput ? VariableKind.Output : VariableKind.Input, false);
            row.Symbol = v;
            List<VariableSymbol> rows = row.IsOutput ? Outputs : Inputs;
            row.Index = rows.Count;
            rows.Add(v);
        }

        /// <summary>A literal, where an enum value (Element.Fire) counts as one too, also inside a collection literal.</summary>
        bool IsDefaultLiteral(Expression e)
        {
            if (e is MemberExpression m && m.Object is NameExpression n)
                return FindVariable(n.Name.Text) == null && _schema.FindGlobal(n.Name.Text) == null && _schema.FindType(n.Name.Text)?.kind == TypeKind.Enum;
            if (e is PairExpression p) return IsDefaultLiteral(p.Key) && IsDefaultLiteral(p.Value);
            if (!(e is CollectionExpression c)) return IsLiteral(e);
            foreach (Expression el in c.Elements)
                if (!IsDefaultLiteral(el)) return false;
            if (c.Keys != null)
                foreach (Expression k in c.Keys)
                    if (!IsDefaultLiteral(k)) return false;
            return true;
        }

        internal static bool IsLiteral(Expression e)
        {
            if (e is LiteralExpression) return true;
            if (e is PairExpression p) return IsLiteral(p.Key) && IsLiteral(p.Value);
            if (e is VectorExpression v)
            {
                foreach (Expression el in v.Elements)
                    if (!(el is LiteralExpression lit) || (lit.Kind != LiteralKind.Int && lit.Kind != LiteralKind.Float))
                        return false;
                return true;
            }
            if (e is CollectionExpression c)
            {
                foreach (Expression el in c.Elements)
                    if (!IsLiteral(el)) return false;
                if (c.Keys != null)
                    foreach (Expression k in c.Keys)
                        if (!IsLiteral(k)) return false;
                return true;
            }
            return false;
        }

        void CheckSignature(Script script)
        {
            CheckSignatureSide(script, false, _options.ExpectedInputs, _options.ExpectedInputNames);
            CheckSignatureSide(script, true, _options.ExpectedOutputs, _options.ExpectedOutputNames);
        }

        void CheckSignatureSide(Script script, bool output, IReadOnlyList<TinyType> expected, IReadOnlyList<string> names)
        {
            if (expected == null) return;
            string side = output ? "out" : "in";
            List<HeaderRow> rows = new();
            foreach (HeaderRow r in script.Header)
                if (r.IsOutput == output) rows.Add(r);

            for (int i = 0; i < expected.Count || i < rows.Count; i++)
            {
                string name = names != null && i < names.Count ? names[i] : null;
                if (i >= rows.Count)
                {
                    TextSpan span = rows.Count > 0 ? rows[rows.Count - 1].Span : new(0, 0, 1, 1);
                    Error(span, $"Missing signature variable: {side} {expected[i]?.name ?? "?"}{(string.IsNullOrEmpty(name) ? "" : " " + name)}");
                    continue;
                }
                if (i >= expected.Count)
                {
                    Error(rows[i].Span, $"Extra signature variable: the C# signature has {expected.Count} {(output ? "output" : "input")}{(expected.Count == 1 ? "" : "s")}");
                    continue;
                }
                TinyType want = expected[i];
                TinyType got = rows[i].Symbol != null ? rows[i].Symbol.type : TinyType.error;
                if (got.IsError || want == null || got == want) continue;
                Error(rows[i].TypeName.Span, $"Wrong signature variable: the {Ordinal(i + 1)} {(output ? "output" : "input")}'s type should be {want.name}{(string.IsNullOrEmpty(name) ? "" : $" ({name})")} instead of {got.name}");
            }
        }

        /// <summary>1st, 2nd, 3rd, 4th ... 11th, 12th, 13th ... 21st.</summary>
        static string Ordinal(int n)
        {
            int last2 = n % 100;
            if (last2 >= 11 && last2 <= 13) return n + "th";
            switch (n % 10)
            {
                case 1: return n + "st";
                case 2: return n + "nd";
                case 3: return n + "rd";
                default: return n + "th";
            }
        }

        // ---- Scopes and names ---------------------------------------------------------------

        void PushScope() => _scope = new(_scope);

        void PopScope()
        {
            foreach (VariableSymbol v in _scope.InOrder)
            {
                if (_scope.Parent != null) _endedScopeNames.Add(v.name);
                if (_options.WarnUnusedVariables && v.kind == VariableKind.Local && !v.IsRead && !v.type.IsError && !_unresolvedNames.Contains(v.name))
                    _diagnostics.Warning(v.declarationSpan, $"'{v.name}' is never used");
            }
            _scope = _scope.Parent;
        }

        VariableSymbol FindVariable(string name)
        {
            for (Scope s = _scope; s != null; s = s.Parent)
                if (s.Variables.TryGetValue(name, out VariableSymbol v)) return v;
            return name == ProgressName ? _progress : name == SubscribersName ? _subscribers : null;
        }

        /// <summary>A use of 'prog': it belongs to the innermost fork, or to the main code.</summary>
        void UseProgress(TextSpan at)
        {
            if (!IsCoroutine)
            {
                if (_suppressCoroutineErrors == 0) Error(at, "'prog' is only for a TinyCoroutine");
                return;
            }
            if (_forks.Count > 0) _forks[_forks.Count - 1].UsesProgress = true;
            else if (_script != null) _script.UsesProgress = true;
        }

        TinyType ResolveType(NameToken name)
        {
            if (name.Arguments != null || LanguageSchema.IsGenericName(name.Text)) return ResolveCollectionType(name);
            TinyType t = _schema.FindType(name.Text);
            if (t != null) return t;
            if (name.Text == "void")
                Error(name.Span, "'void' is not a variable type");
            else if (name.Text == "var")
                Error(name.Span, "'var' is not supported: write the type, for example int or float");
            else if (name.Text == "double")
                Error(name.Span, "Unknown type 'double': TinyLang uses float");
            else
                Error(name.Span, $"Unknown type '{name.Text}'");
            return TinyType.error;
        }

        /// <summary>list&lt;T&gt;, set&lt;T&gt;, map&lt;K, V&gt; or pair&lt;K, V&gt;.</summary>
        TinyType ResolveCollectionType(NameToken name)
        {
            int open = name.Text.IndexOf('<');
            string kind = open < 0 ? name.Text : name.Text.Substring(0, open);
            if (LanguageSchema.OldCollectionName(kind) is string lower)
            {
                Error(name.Span, $"The collections are lowercase: write {lower + name.Text.Substring(kind.Length)}");
                kind = lower;
            }
            if (!LanguageSchema.IsGenericName(kind))
            {
                Error(name.Span, $"'{kind}' has no type arguments: only list<T>, set<T>, map<K, V> and pair<K, V> have");
                return TinyType.error;
            }
            int want = kind == "map" || kind == "pair" ? 2 : 1;
            if ((name.Arguments?.Length ?? 0) != want)
            {
                Error(name.Span, want == 2 ? $"A {kind} needs its key and value types, for example {kind}<string, int>" : $"A {kind} needs its item type, for example {kind}<int>");
                return TinyType.error;
            }
            var args = new TinyType[want];
            for (int i = 0; i < want; i++)
            {
                args[i] = ResolveType(name.Arguments[i]);
                if (args[i].IsError) return TinyType.error;
            }
            switch (kind)
            {
                case "list": return _schema.ListOf(args[0]);
                case "set": return _schema.SetOf(args[0]);
                case "pair": return _schema.PairOf(args[0], args[1]);
                default: return _schema.MapOf(args[0], args[1]);
            }
        }

        /// <param name="check">False for a name the code can't write, such as the hidden pair of for (K k, V v in map).</param>
        VariableSymbol Declare(NameToken name, TinyType type, VariableKind kind, bool isRef, bool check = true)
        {
            var v = new VariableSymbol(name.Text, type, kind, name.Span, isRef, _scope.Depth);
            bool ok = true;
            if (!check)
            {
                // no name rules: the code can't write it, so it can't clash
            }
            else if (Lexer.IsKeyword(name.Text))
            {
                ok = false; // already reported by the parser
            }
            else if (name.Text == ProgressName)
            {
                Error(name.Span, "'prog' is built in: the main code and every fork have their own, to report how far they are (0..1)");
                ok = false;
            }
            else if (_subscribers != null && name.Text == SubscribersName)
            {
                Error(name.Span, "'subscribers' is built in: how many C# listeners the TinyEvent has");
                ok = false;
            }
            else if (_schema.FindType(name.Text) != null || LanguageSchema.IsGenericName(name.Text))
            {
                Error(name.Span, $"'{name.Text}' is a type name and can't be used as a variable name");
                ok = false;
            }
            else if (_schema.FindGlobal(name.Text) != null)
            {
                Error(name.Span, $"'{name.Text}' is already a global of this language");
                ok = false;
            }
            else
            {
                VariableSymbol existing = FindVariable(name.Text);
                if (existing != null)
                {
                    if (_scope.Variables.ContainsKey(name.Text))
                        Error(name.Span, $"'{name.Text}' is already declared on line {existing.declarationSpan.Line}");
                    else
                        Error(name.Span, $"'{name.Text}' is already declared in an outer block on line {existing.declarationSpan.Line}; a name always means one variable");
                    ok = false;
                }
            }
            if (ok)
            {
                _scope.Variables.Add(v.name, v);
                _scope.InOrder.Add(v);
                Variables.Add(v);
                if (isRef && kind == VariableKind.Local) Refs.Add(v);
            }
            return v;
        }

        void ReportUnknownName(NameToken name)
        {
            string n = name.Text;
            _unresolvedNames.Add(n);
            TinyType type = _schema.FindType(n);
            if (type != null && type.kind == TypeKind.Enum)
                Error(name.Span, $"'{n}' is a type, not a value: write one of its values, like {n}.{type.EnumNames[0]}");
            else if (_schema.FindFunctions(n).Count > 0)
                Error(name.Span, $"'{n}' is a function: call it with ( )");
            else if (_schema.FindType(n) != null)
                Error(name.Span, $"'{n}' is a type, not a value");
            else if (_endedScopeNames.Contains(n))
                Error(name.Span, $"'{n}' is not visible here: it was declared inside a block that has ended");
            else if (_allDeclaredNames.Contains(n))
                Error(name.Span, $"'{n}' is used before it is declared");
            else
                Error(name.Span, $"Unknown name '{n}'");
        }

        // ---- Statements ---------------------------------------------------------------------

        void CheckStatement(Statement statement, bool forHeader = false)
        {
            Statement host = _waitHost;
            string reason = _noWaitReason;
            _waitHost = null;
            _noWaitReason = "a wait can only be a statement of its own, or the value of '=' or of a declaration, for example: prog = wait seconds 2";
            if (forHeader)
                _noWaitReason = "a wait can't be in a for header";
            else
            {
                switch (statement)
                {
                    case VariableDeclaration d when d.Compound == null && d.Initializer != null && !(d.Initializer is ForkExpression):
                    case Assignment a when a.Operator == AssignmentOperator.Assign && !(a.Value is ForkExpression):
                    case ExpressionStatement _:
                        _waitHost = statement;
                        break;
                    case Assignment _:
                    case VariableDeclaration vd when vd.Compound != null:
                        _noWaitReason = "a wait can't be in '+=', '-=' ...: the statement runs again on every frame of the wait, so write it with '=', for example: prog = ((wait seconds 1) + i) / 7";
                        break;
                }
            }
            try
            {
                switch (statement)
                {
                    case VariableDeclaration d: CheckDeclaration(d); break;
                    case Assignment a: CheckAssignment(a); break;
                    case TupleAssignment t: CheckTupleAssignment(t); break;
                    case ExpressionStatement e: CheckExpressionStatement(e); break;
                    case IfStatement i: CheckIf(i); break;
                    case WhileStatement w: CheckWhile(w); break;
                    case ForStatement f: CheckFor(f); break;
                    case RowStatement r: CheckRow(r.Row); break;
                    case StopStatement st: CheckStop(st); break;
                    case BreakStatement _: CheckLoopJump(statement, "break"); break;
                    case ContinueStatement _: CheckLoopJump(statement, "continue"); break;
                    case LogStatement l:
                        CheckExpression(l.Value);
                        if (!l.Value.Type.IsError && RequireValue(l.Value)) RequireTyped(l.Value);
                        break;
                    case InvokeStatement _:
                        if (_options.Kind != ScriptKind.Event) Error(statement.Span, "'invoke' is only allowed in a TinyEvent");
                        break;
                    case ReturnStatement _:
                    case ErrorStatement _: break;
                }
                if (statement.WaitCall != null) CheckWaitStatement(statement);
            }
            finally
            {
                _waitHost = host;
                _noWaitReason = reason;
            }
        }

        /// <summary>
        /// A statement with a wait runs again on every frame of the wait (with the wait's progress so
        /// far), so nothing else in it may have a side effect: no call of a function that returns nothing.
        /// </summary>
        void CheckWaitStatement(Statement s)
        {
            var calls = new List<CallExpression>();
            switch (s)
            {
                case VariableDeclaration d: Calls(d.Initializer, calls); break;
                case Assignment a: Calls(a.Object, calls); Calls(a.Index, calls); Calls(a.Value, calls); break;
                case TupleAssignment t:
                    Calls(t.Value, calls);
                    foreach (Assignment a in t.Targets) { Calls(a.Object, calls); Calls(a.Index, calls); }
                    break;
                case ExpressionStatement e:
                    Calls(e.Expression, calls);
                    if (e.Expression is CallExpression top && top != s.WaitCall && top.Function != null)
                    {
                        Error(top.Name.Span, $"'{top.Name.Text}' can't take a wait: the statement runs again on every frame of the wait. Wait first, on a line of its own");
                        return;
                    }
                    break;
            }
            foreach (CallExpression c in calls)
                if (c != s.WaitCall && c.Function != null && c.Function.returnType == TinyType.@void)
                    Error(c.Name.Span, $"'{c.Name.Text}' can't be in the statement of a wait: the statement runs again on every frame of the wait");
        }

        static void Calls(Expression e, List<CallExpression> into)
        {
            switch (e)
            {
                case CallExpression c:
                    into.Add(c);
                    foreach (Expression a in c.Arguments) Calls(a, into);
                    break;
                case MemberExpression m: Calls(m.Object, into); break;
                case UnaryExpression u: Calls(u.Operand, into); break;
                case BinaryExpression b: Calls(b.Left, into); Calls(b.Right, into); break;
                case ConditionalExpression c:
                    Calls(c.Condition, into);
                    Calls(c.WhenTrue, into);
                    Calls(c.WhenFalse, into);
                    break;
                case VectorExpression v:
                    foreach (Expression el in v.Elements) Calls(el, into);
                    break;
                case PairExpression p: Calls(p.Key, into); Calls(p.Value, into); break;
                case CollectionExpression col:
                    foreach (Expression el in col.Elements) Calls(el, into);
                    if (col.Keys != null)
                        foreach (Expression k in col.Keys) Calls(k, into);
                    break;
                case IndexExpression ix: Calls(ix.Object, into); Calls(ix.Index, into); break;
            }
        }

        /// <summary>
        /// A row's line declares its variable. A computed out value is checked first, like a local's
        /// initializer, so it sees only what is declared above the row.
        /// </summary>
        void CheckRow(HeaderRow row)
        {
            Expression computed = row.Computed;
            bool fork = computed is ForkExpression;
            if (fork) Error(computed.Span, "An out row's value can't be a fork");
            else if (computed != null) CheckExpression(computed);
            CheckHeaderRow(row);
            if (computed != null && !fork && row.Symbol != null) Convert(computed, row.Symbol.type);
        }

        void CheckBlock(Block block)
        {
            if (block == null) return;
            PushScope();
            foreach (Statement s in block.Statements) CheckStatement(s);
            PopScope();
        }

        void CheckDeclaration(VariableDeclaration d)
        {
            TinyType type = ResolveType(d.TypeName);
            bool isRef = d.IsRef;
            Expression init = d.Initializer;
            if (isRef && !type.IsError && !IsRefType(type))
                Error(d.TypeName.Span, $"A link row needs a reference type, or a list, set or map of one (a map's keys string, int or an enum), but '{type.name}' is not one");
            if (init is ForkExpression fork)
            {
                // Declared first, so the fork block can stop its own task: "task t = fork" … "stop t".
                d.Symbol = Declare(d.Name, type, VariableKind.Local, isRef);
                CheckFork(fork);
                if (!type.IsError && type != TinyType.task)
                    Error(d.TypeName.Span, $"'fork' gives a task, so '{d.Name.Text}' must be declared as 'task', not '{type.name}'");
                return;
            }
            else if (init != null)
            {
                // Declared first, so the value may use the variable itself: "int n = n + 1" reads the value
                // it keeps (from its last time in scope, or the last run; default(T) at first).
                d.Symbol = Declare(d.Name, type, VariableKind.Local, isRef);
                CheckExpression(init);
                Convert(init, type);
                return;
            }
            d.Symbol = Declare(d.Name, type, VariableKind.Local, isRef);
            // "int o += g": declared first, then checked like the assignment "o += g".
            if (d.Compound != null) CheckAssignment(d.Compound);
        }

        /// <summary>A reference type, or a List / Set of one, or a Map from string, int or an enum to one: what the Inspector can set.</summary>
        static bool IsRefType(TinyType t)
        {
            switch (t.kind)
            {
                case TypeKind.Reference: return true;
                case TypeKind.List:
                case TypeKind.Set: return t.ElementType.kind == TypeKind.Reference;
                case TypeKind.Map:
                    TypeKind key = t.KeyType.kind;
                    return t.ElementType.kind == TypeKind.Reference && (key == TypeKind.String || key == TypeKind.Int || key == TypeKind.Enum);
                default: return false;
            }
        }

        /// <summary>A TinyObservable runs again when its links change, so it only reads them: no value, property or void method of one.</summary>
        void CheckLinkUnchanged(VariableSymbol v, TextSpan at)
        {
            if (v != null && v.isRef && _options.Kind == ScriptKind.Observable)
                Error(at, $"A TinyObservable only reads its links: it can't change '{v.name}'");
        }

        /// <summary>The variable an object expression starts from (v, v.a.b, v[i]), or null.</summary>
        static VariableSymbol RootVariable(Expression e) => e switch
        {
            NameExpression n => n.Variable,
            MemberExpression m => RootVariable(m.Object),
            IndexExpression ix => RootVariable(ix.Object),
            _ => null,
        };

        /// <summary>A link collection is set in the Inspector: the code can read it, not change it.</summary>
        void CheckNotRef(Expression collection, TextSpan at)
        {
            if (collection is NameExpression n && n.Variable != null && n.Variable.isRef)
                Error(at, $"'{n.Name.Text}' is a link row: its items are set in the Inspector, and the code can't change them");
        }

        void CheckAssignment(Assignment a)
        {
            TinyType targetType = a.Index != null ? CheckIndex(a.Object, a.Index) : a.Object != null ? CheckPropertyTarget(a) : CheckValueTarget(a);
            if (a.Index != null)
            {
                CheckNotIterated(a.Object, a.Index.Span);
                CheckNotRef(a.Object, a.Index.Span);
            }

            Expression value = a.Value;
            if (value is ForkExpression fork)
            {
                CheckFork(fork);
                if (a.Operator != AssignmentOperator.Assign)
                    Error(a.OperatorSpan, "A fork can only be assigned with '='");
                else if (a.Object != null)
                    Error(fork.Span, "A fork can only be assigned to a variable");
                else if (!targetType.IsError && targetType != TinyType.task)
                    Error(fork.Span, $"'fork' gives a task, but '{a.Target.Text}' is {Article(targetType)}");
                return;
            }

            if (a.Operator == AssignmentOperator.Increment || a.Operator == AssignmentOperator.Decrement)
            {
                value.Type = value.ConvertedType = TinyType.@int;
                if (!targetType.IsError && targetType != TinyType.@int && targetType != TinyType.@float)
                    Error(a.OperatorSpan, $"'{(a.Operator == AssignmentOperator.Increment ? "++" : "--")}' works only on int and float variables, but '{a.Target.Text}' is {Article(targetType)}");
                return;
            }

            if (value.Type == null) CheckExpression(value);
            if (a.Operator == AssignmentOperator.Assign)
            {
                Convert(value, targetType);
                return;
            }

            if (targetType.IsError || value.Type.IsError) return;
            if (!RequireValue(value)) return;

            if (a.Operator == AssignmentOperator.Add && targetType == TinyType.@string)
            {
                if (!RequireTyped(value)) return;
                value.ConvertedType = value.Type;
                a.IsStringConcat = true;
                return;
            }

            var left = new NameExpression { Name = a.Target, Span = a.Target.Span, Type = targetType, ConvertedType = targetType };
            var bin = new BinaryExpression
            {
                Operator = ToBinary(a.Operator),
                OperatorSpan = a.OperatorSpan,
                Left = left,
                Right = value,
                Span = a.Span,
            };
            CheckBinaryOperator(bin, LanguageSchema.OperatorText(ToBinary(a.Operator)) + "=");
            a.OperatorFunction = bin.OperatorFunction;
            if (bin.Type.IsError) return;
            if (ConversionCost(bin.Type, targetType) < 0)
                Error(a.Span, $"'{a.Target.Text} {LanguageSchema.OperatorText(ToBinary(a.Operator))}= …' gives {Article(bin.Type)}, which can't be stored in {Article(targetType)} variable");
        }

        /// <summary>
        /// A variable of a state type: a value (or a compound operator) sets the state's value; another state rebinds a
        /// writable variable. A link row or a loop variable can only have its value set.
        /// </summary>
        TinyType CheckValueTarget(Assignment a)
        {
            VariableSymbol v = FindVariable(a.Target.Text);
            PropertySymbol p = v?.type.valueProperty;
            if (p == null || a.Value is ForkExpression) return CheckVariableTarget(a);
            if (a.Operator == AssignmentOperator.Assign && !v.isRef && !v.IsReadOnly && !CheckExpression(a.Value).IsError && ConversionCost(a.Value, v.type) >= 0)
                return CheckVariableTarget(a);
            a.Symbol = v;
            a.SetsValue = true;
            v.IsRead = true; // setting the value reads the variable's state
            CheckLinkUnchanged(v, a.Target.Span);
            if (p.setter == null)
            {
                Error(a.Target.Span, $"'{a.Target.Text}' is {Article(v.type)}, and its value can't be set");
                return TinyType.error;
            }
            a.Property = p;
            return p.type;
        }

        TinyType CheckVariableTarget(Assignment a)
        {
            VariableSymbol target = FindVariable(a.Target.Text);
            if (target == null)
            {
                if (_schema.FindGlobal(a.Target.Text) != null)
                    Error(a.Target.Span, $"'{a.Target.Text}' is a read-only global");
                else
                    ReportUnknownName(a.Target);
                return TinyType.error;
            }
            a.Symbol = target;
            if (target == _progress) UseProgress(a.Target.Span);
            if (target.isRef)
                Error(a.Target.Span, $"'{a.Target.Text}' is a link row: its object is set in the Inspector, and the code can't change it");
            if (target == _subscribers)
                Error(a.Target.Span, "'subscribers' counts the TinyEvent's C# listeners, and the code can't change it");
            else if (target.IsReadOnly)
                Error(a.Target.Span, $"'{a.Target.Text}' names a part of the loop's pair, and the code can't change it");
            return target.type;
        }

        /// <summary>v.x = …: a property of a value type is set on a copy that goes back into the variable, so v must be a variable.</summary>
        TinyType CheckPropertyTarget(Assignment a)
        {
            PropertySymbol p = CheckProperty(a.Object, a.Target);
            if (p == null) return TinyType.error;
            if (p.setter == null)
            {
                Error(a.Target.Span, $"'{a.Object.Type.name}.{p.name}' is read-only");
                return TinyType.error;
            }
            CheckLinkUnchanged(RootVariable(a.Object), a.Target.Span);
            if (a.Object.Type.kind == TypeKind.Value)
            {
                if (!(a.Object is NameExpression n && n.Variable != null))
                {
                    Error(a.Object.Span, $"'{p.name}' can only be set on a variable: {a.Object.Type.name} is a value, so this would only change a copy. Store it in a variable first");
                    return TinyType.error;
                }
                a.Symbol = n.Variable;
            }
            a.Property = p;
            return p.type;
        }

        /// <summary>Checks obj and finds its property 'name'; reports and returns null when there is none.</summary>
        PropertySymbol CheckProperty(Expression obj, NameToken name)
        {
            if (TryBindTypeName(obj, out TinyType type))
            {
                PropertySymbol sp = type.FindStaticProperty(name.Text);
                if (sp != null) return sp;
                Error(name.Span, type.FindStaticMethods(name.Text).Count > 0
                    ? $"'{type.name}.{name.Text}' is a function: call it with ( )"
                    : $"{type.name} has no value '{name.Text}'");
                return null;
            }
            TinyType t = CheckExpression(obj);
            if (t.IsError || !RequireValue(obj) || !RequireTyped(obj)) return null;
            PropertySymbol p = t.FindProperty(name.Text);
            if (p != null) return p;
            if (t.FindStaticProperty(name.Text) != null)
                Error(name.Span, $"'{name.Text}' belongs to the type: write {t.name}.{name.Text}");
            else if (t.FindMethods(name.Text).Count > 0)
                Error(name.Span, $"'{name.Text}' is a method of {t.name}: call it with ( )");
            else
                Error(name.Span, $"{t.name} has no property '{name.Text}'");
            return null;
        }

        /// <summary>The object of Element.Fire or Element.All(): the name of an enum type that no variable or global hides.</summary>
        bool TryBindTypeName(Expression e, out TinyType type)
        {
            type = null;
            if (!(e is NameExpression n) || FindVariable(n.Name.Text) != null || _schema.FindGlobal(n.Name.Text) != null) return false;
            TinyType t = _schema.FindType(n.Name.Text);
            if (t == null || t.kind != TypeKind.Enum) return false;
            n.TypeName = type = t;
            n.Type = n.ConvertedType = t;
            return true;
        }

        static BinaryOperator ToBinary(AssignmentOperator op)
        {
            switch (op)
            {
                case AssignmentOperator.Add: return BinaryOperator.Add;
                case AssignmentOperator.Subtract: return BinaryOperator.Subtract;
                case AssignmentOperator.Multiply: return BinaryOperator.Multiply;
                case AssignmentOperator.Power: return BinaryOperator.Power;
                default: return BinaryOperator.Divide;
            }
        }

        /// <summary>
        /// (a, b) = F(…): F gives a tuple of as many values, and each goes into its target like a plain '=' (with the
        /// same conversions, int to float for example).
        /// </summary>
        void CheckTupleAssignment(TupleAssignment t)
        {
            Expression saved = _tupleValue;
            _tupleValue = t.Value;
            TinyType type;
            try { type = CheckExpression(t.Value); }
            finally { _tupleValue = saved; }

            IReadOnlyList<TinyType> items = type.TupleElements;
            if (!type.IsError && items == null)
                Error(t.Value.Span, $"(…) = needs a function that gives several values, but this gives {(type == TinyType.@void ? "nothing" : Article(type))}");
            else if (items != null && items.Count != t.Count)
                Error(t.OperatorSpan, $"'{(t.Value is CallExpression c ? c.Name.Text : "This")}' gives {items.Count} values {type.name}, but there are {t.Count} places for them");
            bool fits = items != null && items.Count == t.Count;
            foreach (Assignment a in t.Targets)
            {
                var item = (TupleItemExpression)a.Value;
                item.Type = item.ConvertedType = fits ? items[item.Index] : TinyType.error;
                CheckAssignment(a);
            }
        }

        void CheckExpressionStatement(ExpressionStatement s)
        {
            switch (s.Expression)
            {
                case CallExpression call:
                    CheckCall(call, true);
                    break;
                case ForkExpression fork:
                    CheckFork(fork);
                    break;
                case ErrorExpression e:
                    e.Type = e.ConvertedType = TinyType.error;
                    break;
                default:
                    if (s.Expression != null) CheckExpression(s.Expression);
                    break;
            }
        }

        void CheckCondition(Expression condition, string keyword)
        {
            if (condition == null) return;
            CheckExpression(condition);
            if (condition.Type.IsError) return;
            if (condition.Type == TinyType.@void || ConversionCost(condition, TinyType.@bool) < 0)
            {
                Error(condition.Span, $"The condition of '{keyword}' must be a bool, not {Article(condition.Type)}");
                return;
            }
            ApplyConversion(condition, TinyType.@bool);
        }

        void CheckIf(IfStatement s)
        {
            foreach (IfBranch b in s.Branches)
            {
                CheckCondition(b.Condition, "if");
                CheckBlock(b.Body);
            }
            CheckBlock(s.Else);
        }

        void CheckWhile(WhileStatement s)
        {
            CheckCondition(s.Condition, "while");
            _loops++;
            CheckBlock(s.Body);
            _loops--;
        }

        void CheckFor(ForStatement s)
        {
            PushScope(); // the loop variable lives here, outside the body
            if (s.Collection != null) CheckForIn(s);
            else
            {
                if (s.Initializer != null) CheckStatement(s.Initializer, true);
                CheckCondition(s.Condition, "for");
                if (s.Step != null) CheckStatement(s.Step, true);
            }
            if (s.Collection != null) _iterated.Add(s.Collection);
            _loops++;
            CheckBlock(s.Body);
            _loops--;
            if (s.Collection != null) _iterated.RemoveAt(_iterated.Count - 1);
            PopScope();
        }

        /// <summary>
        /// for (T x in list or set), for (K key in map) or for (pair&lt;K, V&gt; p in map): the loop variable has the item
        /// (key, pair) type exactly. pair&lt;K k, V v&gt; p and (K k, V v) also give the pair's parts read-only names.
        /// </summary>
        void CheckForIn(ForStatement s)
        {
            var item = (VariableDeclaration)s.Initializer;
            TinyType itemType = ResolveType(item.TypeName);
            Expression c = s.Collection;
            TinyType t = CheckExpression(c);
            if (t.IsUntyped && !itemType.IsError)
                t = ConvertTo(c, c is CollectionExpression { Keys: not null } && itemType.kind == TypeKind.Pair
                    ? _schema.MapOf(itemType.KeyType, itemType.ElementType) : _schema.ListOf(itemType));
            if (!t.IsError && RequireValue(c) && RequireTyped(c))
            {
                if (!t.IsCollection)
                    Error(c.Span, $"'for … in' goes over a list, a set or a map, not {Article(t)}");
                else if (t.kind != TypeKind.Map)
                    LoopVariableType(item, itemType, t.ElementType, t);
                else if (!itemType.IsError && itemType != t.KeyType && itemType.kind != TypeKind.Pair)
                    Error(item.TypeName.Span, $"{Article(t)} gives its keys or its pairs: for ({t.KeyType.name} key in …) or for (pair<{t.KeyType.name}, {t.ElementType.name}> p in …)");
                else
                    LoopVariableType(item, itemType, itemType.kind == TypeKind.Pair ? _schema.PairOf(t.KeyType, t.ElementType) : t.KeyType, t);
            }
            bool hidden = s.KeyName != null && s.ValueName != null && item.Name.Text.StartsWith("(");
            item.Symbol = Declare(item.Name, itemType, VariableKind.Local, false, !hidden);
            if (s.KeyName == null && s.ValueName == null) return;
            item.Symbol.IsRead = true; // read through its parts' names
            if (s.KeyName != null) s.KeySymbol = DeclarePart(s.KeyName, itemType.IsError ? TinyType.error : itemType.KeyType);
            if (s.ValueName != null) s.ValueSymbol = DeclarePart(s.ValueName, itemType.IsError ? TinyType.error : itemType.ElementType);
        }

        VariableSymbol DeclarePart(NameToken name, TinyType type)
        {
            VariableSymbol v = Declare(name, type, VariableKind.Local, false);
            v.IsReadOnly = true;
            return v;
        }

        void LoopVariableType(VariableDeclaration d, TinyType declared, TinyType given, TinyType collection)
        {
            if (!declared.IsError && declared != given)
                Error(d.TypeName.Span, $"{Article(collection)} gives {given.name} values here, so declare '{d.Name.Text}' as {given.name}");
        }

        /// <summary>'break' and 'continue' act on the innermost loop, which must be in the same fork block (a fork block is its own flow).</summary>
        void CheckLoopJump(Statement s, string keyword)
        {
            if (_loops > 0) return;
            if (_loopsOutsideForks.Exists(n => n > 0))
                Error(s.Span, $"'{keyword}' can't leave a fork block: it only acts on a loop inside the same fork block. Use 'stop fork' to end the fork block");
            else
                Error(s.Span, $"'{keyword}' can only be inside a loop (while, loop or for)");
        }

        void CheckStop(StopStatement s)
        {
            if (s.IsFork && _forks.Count == 0)
                Error(s.Span, "'stop fork' stops the fork block it is in, so it can only be inside a fork block");
            foreach (Expression t in s.Tasks)
            {
                CheckExpression(t);
                // A task, or a List<task>: "stop a, list".
                Convert(t, t.Type is { kind: TypeKind.List } list && list.ElementType == TinyType.task ? list : TinyType.task);
            }
        }

        void CheckFork(ForkExpression fork)
        {
            fork.Type = fork.ConvertedType = TinyType.task;
            bool reported = false;
            if (!IsCoroutine && _suppressCoroutineErrors == 0)
            {
                Error(new(fork.Span.Start, 4, fork.Span.Line, fork.Span.Column), OnlyOverTime("'fork' is"));
                reported = true;
            }
            if (reported) _suppressCoroutineErrors++;
            _forks.Add(fork);
            _loopsOutsideForks.Add(_loops);
            _loops = 0;
            try
            {
                if (fork.Body != null) CheckBlock(fork.Body);
                // "fork wait …": the task's progress is the wait's.
                if (fork.Wait != null && IsCoroutine) fork.UsesProgress = true;
            }
            finally
            {
                _forks.RemoveAt(_forks.Count - 1);
                _loops = _loopsOutsideForks[_loopsOutsideForks.Count - 1];
                _loopsOutsideForks.RemoveAt(_loopsOutsideForks.Count - 1);
                if (reported) _suppressCoroutineErrors--;
            }
        }

        // ---- Expressions --------------------------------------------------------------------

        TinyType CheckExpression(Expression e)
        {
            TinyType t = CheckExpressionCore(e);
            if (t.kind == TypeKind.Tuple && e != _tupleValue)
            {
                string name = e is CallExpression call ? call.Name.Text : "This";
                Error(e.Span, $"'{name}' gives several values {t.name}: take them with (a, b) = {name}(…)");
                t = TinyType.error;
            }
            e.Type = t;
            e.ConvertedType = t;
            return t;
        }

        TinyType CheckExpressionCore(Expression e)
        {
            switch (e)
            {
                case LiteralExpression lit:
                    switch (lit.Kind)
                    {
                        case LiteralKind.Int: return TinyType.@int;
                        case LiteralKind.Float: return TinyType.@float;
                        case LiteralKind.Bool: return TinyType.@bool;
                        default: return TinyType.@string;
                    }

                case NameExpression name:
                {
                    VariableSymbol v = FindVariable(name.Name.Text);
                    if (v != null)
                    {
                        if (v == _progress) UseProgress(name.Span);
                        v.IsRead = true;
                        name.Variable = v;
                        return v.type;
                    }
                    GlobalSymbol g = _schema.FindGlobal(name.Name.Text);
                    if (g != null)
                    {
                        name.Global = g;
                        return g.type;
                    }
                    ReportUnknownName(name.Name);
                    return TinyType.error;
                }

                case CallExpression call:
                    CheckCall(call, false);
                    return call.Type;

                case TupleItemExpression item:
                    return item.Type ?? TinyType.error;

                case MemberExpression m:
                    m.Property = CheckProperty(m.Object, m.Name);
                    return m.Property?.type ?? TinyType.error;

                case UnaryExpression u:
                    CheckExpression(u.Operand);
                    return CheckUnaryOperator(u);

                case BinaryExpression b:
                    CheckExpression(b.Left);
                    CheckExpression(b.Right);
                    CheckBinaryOperator(b, LanguageSchema.OperatorText(b.Operator));
                    return b.Type;

                case ConditionalExpression c:
                    return CheckConditional(c);

                case VectorExpression v:
                {
                    bool ok = true;
                    foreach (Expression el in v.Elements)
                    {
                        CheckExpression(el);
                        if (el.Type.IsError || !RequireValue(el)) ok = false;
                    }
                    return ok ? TinyType.untypedVector : TinyType.error;
                }

                case PairExpression p:
                {
                    CheckExpression(p.Key);
                    CheckExpression(p.Value);
                    bool ok = !p.Key.Type.IsError && RequireValue(p.Key) && !p.Value.Type.IsError && RequireValue(p.Value);
                    return ok ? TinyType.untypedPair : TinyType.error;
                }

                case CollectionExpression col:
                {
                    bool ok = true;
                    foreach (Expression el in col.Elements)
                    {
                        CheckExpression(el);
                        if (el.Type.IsError || !RequireValue(el)) ok = false;
                    }
                    if (col.Keys != null)
                        foreach (Expression k in col.Keys)
                        {
                            CheckExpression(k);
                            if (k.Type.IsError || !RequireValue(k)) ok = false;
                        }
                    return ok ? TinyType.untypedCollection : TinyType.error;
                }

                case IndexExpression ix:
                    return CheckIndex(ix.Object, ix.Index);

                case ForkExpression fork:
                    // The parser only lets fork appear where it belongs; be defensive anyway.
                    CheckFork(fork);
                    return TinyType.task;

                default: // ErrorExpression
                    return TinyType.error;
            }
        }

        /// <summary>A collection can't change inside a 'for … in' loop over it (Add, Remove, Clear, x[i] = …).</summary>
        void CheckNotIterated(Expression collection, TextSpan at)
        {
            foreach (Expression looped in _iterated)
                if (SameCollection(collection, looped))
                {
                    Error(at, $"'{AstPrinter.Print(collection)}' can't change inside a 'for … in' loop over it: make the changes after the loop");
                    return;
                }
        }

        /// <summary>The same variable, global, or property of the same object (v, a.Items).</summary>
        static bool SameCollection(Expression a, Expression b)
        {
            if (a is NameExpression na && b is NameExpression nb)
                return (na.Variable != null && na.Variable == nb.Variable) || (na.Global != null && na.Global == nb.Global);
            return a is MemberExpression ma && b is MemberExpression mb && ma.Property != null && ma.Property == mb.Property && SameCollection(ma.Object, mb.Object);
        }

        /// <summary>list[i] (an int) or map[key]: the item's type.</summary>
        TinyType CheckIndex(Expression obj, Expression index)
        {
            TinyType t = CheckExpression(obj);
            CheckExpression(index);
            if (t.IsError || !RequireValue(obj) || !RequireTyped(obj)) return TinyType.error;
            if (t.kind != TypeKind.List && t.kind != TypeKind.Map)
            {
                Error(obj.Span, t.kind == TypeKind.Set
                    ? "A set has no order, so it has no [ ]: use Contains, Add and Remove"
                    : $"Only a list or a map has [ ], not {Article(t)}");
                return TinyType.error;
            }
            Convert(index, t.kind == TypeKind.List ? TinyType.@int : t.KeyType);
            return t.ElementType;
        }

        void CheckCall(CallExpression call, bool isStatement)
        {
            TinyType typeName = null;
            bool isStatic = call.IsMethod && TryBindTypeName(call.Arguments[0], out typeName);
            for (int i = isStatic ? 1 : 0; i < call.Arguments.Count; i++) CheckExpression(call.Arguments[i]);
            call.Type = call.ConvertedType = TinyType.error;

            string name = call.Name.Text;
            if (call.IsWait && call.Name.Span.Length == 0) // wait t
            {
                TinyType t = call.Arguments[0].Type;
                if (!t.IsError && t.kind != TypeKind.Task)
                {
                    Error(call.Arguments[0].Span, $"'wait' takes a task, seconds, until, all, any or a call that waits, not {Article(t)}");
                    return;
                }
            }
            string what = $"'{name}'";
            IReadOnlyList<FunctionSymbol> candidates;
            if (isStatic)
            {
                candidates = typeName.FindStaticMethods(name);
                what = $"'{typeName.name}.{name}'";
                if (candidates.Count == 0)
                {
                    Error(call.Name.Span, typeName.FindStaticProperty(name) != null
                        ? $"'{typeName.name}.{name}' is a value, not a function: write it without ( )"
                        : $"{typeName.name} has no function '{name}'");
                    return;
                }
            }
            else if (call.IsMethod)
            {
                Expression obj = call.Arguments[0];
                if (obj.Type.IsError || !RequireValue(obj) || !RequireTyped(obj)) return;
                candidates = obj.Type.FindMethods(name);
                what = $"'{obj.Type.name}.{name}'";
                if (candidates.Count == 0)
                {
                    if (obj.Type.FindStaticMethods(name).Count > 0)
                        Error(call.Name.Span, $"'{name}' belongs to the type: write {obj.Type.name}.{name}()");
                    else Error(call.Name.Span, obj.Type.FindProperty(name) != null
                        ? $"'{name}' is a property of {obj.Type.name}, not a method: write it without ( )"
                        : $"{obj.Type.name} has no method '{name}'");
                    return;
                }
            }
            else candidates = _schema.FindFunctions(name);
            if (candidates.Count == 0)
            {
                if (FindVariable(name) != null || _schema.FindGlobal(name) != null)
                    Error(call.Name.Span, $"'{name}' is a variable, not a function");
                else if (!call.IsMethod && name == "pair")
                    Error(call.Name.Span, "A pair is written key: value, for example \"a\": 1, not pair(key, value)");
                else if (!call.IsMethod && _schema.FindType(name)?.Constructors.Count > 0)
                    CheckConstructorCall(call);
                else if (_schema.FindType(name) != null)
                    Error(call.Name.Span, $"'{name}' is a type, not a function");
                else
                    Error(call.Name.Span, name == "Seconds" ? "Unknown function 'Seconds': wait a time with wait seconds 2" : $"Unknown function '{name}'");
                return;
            }

            FunctionSymbol fn = ResolveOverload(candidates, call.Arguments, call.Name, what, call.IsMethod ? 1 : 0);
            if (fn == null)
            {
                TinyType common = candidates[0].returnType;
                foreach (FunctionSymbol c in candidates)
                    if (c.returnType != common) common = TinyType.error;
                call.Type = call.ConvertedType = common == TinyType.@void ? TinyType.error : common;
                return;
            }

            call.Function = fn;
            call.Type = call.ConvertedType = fn.returnType;
            if (call.IsMethod && fn.returnType == TinyType.@void) CheckLinkUnchanged(RootVariable(call.Arguments[0]), call.Name.Span);
            if (call.IsMethod && fn.isIntrinsic && fn.returnType == TinyType.@void)
            {
                CheckNotIterated(call.Arguments[0], call.Name.Span);
                CheckNotRef(call.Arguments[0], call.Name.Span);
            }
            for (int i = 0; i < call.Arguments.Count; i++)
                ApplyConversion(call.Arguments[i], fn.ParameterTypeAt(i));

            TextSpan waitSpan = call.IsWait ? new(call.Span.Start, 4, call.Span.Line, call.Span.Column) : call.Name.Span;
            if (fn.kind != FunctionKind.Normal && !IsCoroutine)
            {
                if (_suppressCoroutineErrors == 0)
                    Error(waitSpan, OnlyOverTime(call.IsWait ? "'wait' is" : $"'{name}' waits, so it is"));
                return;
            }
            if (call.IsWait != (fn.kind != FunctionKind.Normal))
            {
                Error(call.Name.Span, call.IsWait
                    ? $"'{name}' doesn't wait: 'wait' takes a task, seconds, until, all, any or a call that waits, for example: wait seconds 2"
                    : Parser.IsWaitForm(name) ? $"'{name}' waits: write wait {name} …" : $"'{name}' waits: write wait {name}(…)");
                return;
            }
            if (fn.kind == FunctionKind.Normal) return;
            if (_waitHost == null)
            {
                Error(waitSpan, $"Misplaced 'wait': {_noWaitReason}");
            }
            else if (_waitHost.WaitCall != null)
            {
                Error(waitSpan, $"Only one wait per statement: 'wait {_waitHost.WaitCall.Name.Text}' is already in it");
            }
            else
            {
                _waitHost.WaitCall = call;
            }
        }

        /// <summary>
        /// Vector2(1, 2): the constructor that fits the arguments best, as for a function. pair(k, v) takes its
        /// types from its arguments, so they must have their own types.
        /// </summary>
        void CheckConstructorCall(CallExpression call)
        {
            TinyType type = _schema.FindType(call.Name.Text);
            var candidates = new List<FunctionSymbol>();
            foreach (ConstructorSymbol c in type.Constructors)
                candidates.Add(new FunctionSymbol(type.name, type, c.parameters, FunctionKind.Normal, false, false));
            FunctionSymbol fn = ResolveOverload(candidates, call.Arguments, call.Name, $"'{type.name}'", 0);
            if (fn == null) return;
            call.Constructor = type.Constructors[candidates.IndexOf(fn)];
            call.Type = call.ConvertedType = type;
            for (int i = 0; i < call.Arguments.Count; i++) ApplyConversion(call.Arguments[i], fn.parameters[i]);
        }

        /// <summary>
        /// Picks the candidate with the fewest implicit conversions. Reports and returns null when
        /// nothing fits or two candidates fit equally well. Returns null silently when an argument
        /// already has an error.
        /// </summary>
        /// <param name="skip">1 for a method: its object, the first argument, is not counted or listed in errors.</param>
        FunctionSymbol ResolveOverload(IReadOnlyList<FunctionSymbol> candidates, List<Expression> args, NameToken at, string what, int skip)
        {
            bool valid = true;
            foreach (Expression a in args)
            {
                if (a.Type.IsError) valid = false;
                else if (!RequireValue(a)) valid = false;
            }
            if (!valid) return null;

            FunctionSymbol best = null;
            FunctionSymbol tie = null;
            int bestCost = int.MaxValue;
            bool anyArity = false;
            foreach (FunctionSymbol f in candidates)
            {
                if (!f.AcceptsArgumentCount(args.Count)) continue;
                anyArity = true;
                int total = 0;
                for (int i = 0; i < args.Count && total >= 0; i++)
                {
                    int c = ConversionCost(args[i], f.ParameterTypeAt(i));
                    total = c < 0 ? -1 : total + c;
                }
                if (total < 0) continue;
                if (total < bestCost)
                {
                    best = f;
                    bestCost = total;
                    tie = null;
                }
                else if (total == bestCost)
                {
                    tie = f;
                }
            }

            if (best != null && tie == null) return best;
            if (best != null)
            {
                Error(at.Span, $"The call to {what} is ambiguous between {best} and {tie}");
                return null;
            }

            if (!anyArity && candidates.Count == 1)
            {
                FunctionSymbol only = candidates[0];
                int expected = only.parameters.Length - skip, given = args.Count - skip;
                string count = only.isVariadic ? $"at least {expected}" : expected.ToString();
                Error(at.Span, $"{what} takes {count} argument{(expected == 1 && !only.isVariadic ? "" : "s")}, but {given} {(given == 1 ? "was" : "were")} given");
                return null;
            }

            var sb = new StringBuilder();
            sb.Append("No version of ").Append(what).Append(" takes (");
            for (int i = skip; i < args.Count; i++)
            {
                if (i > skip) sb.Append(", ");
                sb.Append(args[i].Type.name);
            }
            sb.Append("). Available: ");
            for (int i = 0; i < candidates.Count && i < 6; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(candidates[i]);
            }
            if (candidates.Count > 6) sb.Append(", …");
            Error(at.Span, sb.ToString());
            return null;
        }

        TinyType CheckUnaryOperator(UnaryExpression u)
        {
            TinyType t = u.Operand.Type;
            if (t.IsError || !RequireValue(u.Operand)) return TinyType.error;
            string op = LanguageSchema.OperatorText(u.Operator);

            if (u.Operator == UnaryOperator.Not)
            {
                if (ConversionCost(u.Operand, TinyType.@bool) >= 0)
                {
                    ApplyConversion(u.Operand, TinyType.@bool);
                    return TinyType.@bool;
                }
                Error(u.OperatorSpan, $"'!' needs a bool, not {Article(t)}");
                return TinyType.error;
            }

            if (u.Operator == UnaryOperator.Cast) return CheckCast(u);
            if (t.IsNumeric) return t;
            if (t.ValueType.IsNumeric)
            {
                ApplyConversion(u.Operand, t.ValueType);
                return t.ValueType;
            }
            IReadOnlyList<FunctionSymbol> ops = _schema.FindOperators(u.Operator);
            if (ops.Count > 0)
            {
                FunctionSymbol fn = PickSilently(ops, new()
	                { u.Operand });
                if (fn != null)
                {
                    u.OperatorFunction = fn;
                    ApplyConversion(u.Operand, fn.parameters[0]);
                    return fn.returnType;
                }
            }
            if (t.IsUntyped) { RequireTyped(u.Operand); return TinyType.error; }
            Error(u.OperatorSpan, $"Operator '{op}' can't be applied to {Article(t)}");
            return TinyType.error;
        }

        /// <summary>(T) x: an implicit conversion, int ↔ float, or a cast registered with AddCast.</summary>
        TinyType CheckCast(UnaryExpression u)
        {
            TinyType target = _schema.FindType(u.CastTypeName.Text);
            TinyType t = u.Operand.Type;
            if (ConversionCost(u.Operand, target) >= 0)
            {
                ApplyConversion(u.Operand, target);
                return target;
            }
            if (t.IsNumeric && target.IsNumeric) return target;
            FunctionSymbol cast = t.FindCast(target, false);
            if (cast != null)
            {
                u.OperatorFunction = cast;
                return target;
            }
            if (t.IsUntyped) { RequireTyped(u.Operand); return TinyType.error; }
            Error(u.OperatorSpan, $"Can't cast {Article(t)} to {target.name}");
            return TinyType.error;
        }

        /// <summary>Sets b.Type (and the conversions of both sides). Both sides must be checked already.</summary>
        void CheckBinaryOperator(BinaryExpression b, string opText)
        {
            b.Type = b.ConvertedType = TinyType.error;
            Expression l = b.Left, r = b.Right;
            if (l.Type.IsError || r.Type.IsError) return;
            bool lv = RequireValue(l), rv = RequireValue(r);
            if (!lv || !rv) return;
            TinyType lt = l.Type, rt = r.Type;
            TinyType result = TinyType.error;

            switch (b.Operator)
            {
                case BinaryOperator.And:
                case BinaryOperator.Or:
                    if (ConversionCost(l, TinyType.@bool) >= 0 && ConversionCost(r, TinyType.@bool) >= 0)
                    {
                        ApplyConversion(l, TinyType.@bool);
                        ApplyConversion(r, TinyType.@bool);
                        result = TinyType.@bool;
                    }
                    else
                    {
                        Error(b.OperatorSpan, $"'{opText}' needs bool values on both sides, not {lt.name} and {rt.name}");
                        return;
                    }
                    break;

                case BinaryOperator.Add when lt.ValueType == TinyType.@string || rt.ValueType == TinyType.@string:
                    if (!RequireTyped(l) || !RequireTyped(r)) return;
                    ApplyConversion(l, lt.ValueType);
                    ApplyConversion(r, rt.ValueType);
                    b.IsStringConcat = true;
                    result = TinyType.@string;
                    break;

                default:
                    if (lt.IsUntyped && rt.IsUntyped)
                    {
                        RequireTyped(l);
                        return;
                    }
                    // A registered operator wins over the built-in rule (e.g. a language's own == for its vectors).
                    IReadOnlyList<FunctionSymbol> ops = _schema.FindOperators(b.Operator);
                    FunctionSymbol fn = ops.Count > 0 ? PickSilently(ops, new()
	                    { l, r }) : null;
                    if (fn != null)
                    {
                        b.OperatorFunction = fn;
                        ApplyConversion(l, fn.parameters[0]);
                        ApplyConversion(r, fn.parameters[1]);
                        result = fn.returnType;
                    }
                    else result = ResolveBuiltInBinary(b, lt, rt) ?? ResolveBuiltInBinary(b, lt.ValueType, rt.ValueType);
                    if (result == null)
                    {
                        if (lt.IsUntyped) { RequireTyped(l); return; }
                        if (rt.IsUntyped) { RequireTyped(r); return; }
                        Error(b.OperatorSpan, $"Operator '{opText}' can't be applied to {lt.name} and {rt.name}");
                        return;
                    }
                    break;
            }
            b.Type = b.ConvertedType = result;
        }

        /// <summary>The built-in numeric, comparison and equality rules. Null when they don't apply.</summary>
        TinyType ResolveBuiltInBinary(BinaryExpression b, TinyType lt, TinyType rt)
        {
            Expression l = b.Left, r = b.Right;
            bool numeric = lt.IsNumeric && rt.IsNumeric;
            TinyType common = lt == TinyType.@int && rt == TinyType.@int ? TinyType.@int : TinyType.@float;
            switch (b.Operator)
            {
                case BinaryOperator.Add:
                case BinaryOperator.Subtract:
                case BinaryOperator.Multiply:
                case BinaryOperator.Divide:
                case BinaryOperator.Modulo:
                case BinaryOperator.Power:
                    if (!numeric) return null;
                    ApplyConversion(l, common);
                    ApplyConversion(r, common);
                    return common;

                case BinaryOperator.Less:
                case BinaryOperator.LessEqual:
                case BinaryOperator.Greater:
                case BinaryOperator.GreaterEqual:
                    if (!numeric) return null;
                    ApplyConversion(l, common);
                    ApplyConversion(r, common);
                    return TinyType.@bool;

                case BinaryOperator.Equal:
                case BinaryOperator.NotEqual:
                    if (numeric)
                    {
                        ApplyConversion(l, common);
                        ApplyConversion(r, common);
                        return TinyType.@bool;
                    }
                    if (!lt.IsUntyped && ConversionCost(r, lt) >= 0)
                    {
                        ApplyConversion(r, lt);
                        return TinyType.@bool;
                    }
                    if (!rt.IsUntyped && ConversionCost(l, rt) >= 0)
                    {
                        ApplyConversion(l, rt);
                        return TinyType.@bool;
                    }
                    return null;

                default:
                    return null;
            }
        }

        FunctionSymbol PickSilently(IReadOnlyList<FunctionSymbol> candidates, List<Expression> args)
        {
            FunctionSymbol best = null;
            int bestCost = int.MaxValue;
            bool tie = false;
            foreach (FunctionSymbol f in candidates)
            {
                if (!f.AcceptsArgumentCount(args.Count)) continue;
                int total = 0;
                for (int i = 0; i < args.Count && total >= 0; i++)
                {
                    int c = ConversionCost(args[i], f.ParameterTypeAt(i));
                    total = c < 0 ? -1 : total + c;
                }
                if (total < 0) continue;
                if (total < bestCost) { best = f; bestCost = total; tie = false; }
                else if (total == bestCost) tie = true;
            }
            return tie ? null : best;
        }

        TinyType CheckConditional(ConditionalExpression c)
        {
            CheckCondition(c.Condition, "?:");
            TinyType a = CheckExpression(c.WhenTrue);
            TinyType b = CheckExpression(c.WhenFalse);
            if (a.IsError || b.IsError) return TinyType.error;
            bool av = RequireValue(c.WhenTrue), bv = RequireValue(c.WhenFalse);
            if (!av || !bv) return TinyType.error;

            if (a.IsUntyped && a == b) return a;
            if (a == b) return a;
            if (a.IsNumeric && b.IsNumeric)
            {
                ApplyConversion(c.WhenTrue, TinyType.@float);
                ApplyConversion(c.WhenFalse, TinyType.@float);
                return TinyType.@float;
            }
            if (!a.IsUntyped && ConversionCost(c.WhenFalse, a) >= 0 && (b.IsUntyped || ConversionCost(c.WhenTrue, b) < 0))
            {
                ApplyConversion(c.WhenFalse, a);
                return a;
            }
            if (!b.IsUntyped && ConversionCost(c.WhenTrue, b) >= 0)
            {
                ApplyConversion(c.WhenTrue, b);
                return b;
            }
            Error(c.Span, $"The two results of '?:' have different types: {a.name} and {b.name}");
            return TinyType.error;
        }

        // ---- Conversions --------------------------------------------------------------------

        bool RequireValue(Expression e)
        {
            if (e.Type != TinyType.@void) return true;
            string name = e is CallExpression call ? $"'{call.Name.Text}'" : "This";
            Error(e.Span, $"{name} doesn't return a value");
            e.Type = e.ConvertedType = TinyType.error;
            return false;
        }

        bool RequireTyped(Expression e)
        {
            if (!e.Type.IsUntyped) return true;
            if (e is PairExpression p && RequireTyped(p.Key) && RequireTyped(p.Value))
            {
                ApplyConversion(e, _schema.PairOf(p.Key.Type, p.Value.Type));
                return true;
            }
            if (e.Type.IsError) return false;
            Error(e.Span, e.Type == TinyType.untypedVector
                ? "The type of this vector literal is unknown here. Store it in a typed variable first, for example Vector2 v = (1, 2)"
                : "The type of this literal is unknown here. Store it in a typed variable first, for example list<int> numbers = [1, 2]");
            e.Type = e.ConvertedType = TinyType.error;
            return false;
        }

        static int ConversionCost(TinyType from, TinyType to)
        {
            if (from.IsError || to.IsError) return 0;
            if (from == to) return 0;
            if (to == TinyType.any) return from.IsStorable ? 2 : -1;
            if (from == TinyType.@int && to == TinyType.@float) return 1;
            if (from == TinyType.task && to == TinyType.@bool) return 1;
            if (from.FindCast(to, true) != null) return 2;
            if (to == TinyType.@float && from.FindCast(TinyType.@int, true) != null) return 3;
            return -1;
        }

        /// <summary>The cost of implicitly converting e to target: 0 = exact, -1 = impossible.</summary>
        static int ConversionCost(Expression e, TinyType target)
        {
            TinyType t = e.Type;
            if (t == null || t.IsError || target.IsError) return 0;
            if (!t.IsUntyped) return ConversionCost(t, target);
            if (e is VectorExpression v) return BestConstructor(v, target, out _);
            if (e is CollectionExpression col) return CollectionCost(col, target);
            if (e is PairExpression p)
            {
                if (target.kind != TypeKind.Pair) return -1;
                int k = ConversionCost(p.Key, target.KeyType);
                int val = ConversionCost(p.Value, target.ElementType);
                return k < 0 || val < 0 ? -1 : k + val;
            }
            if (e is ConditionalExpression c)
            {
                int a = ConversionCost(c.WhenTrue, target);
                int b = ConversionCost(c.WhenFalse, target);
                if (a < 0 || b < 0) return -1;
                return a > b ? a : b;
            }
            return -1;
        }

        /// <summary>A literal fits a collection type when each item (key, value) converts to it; [] fits any.</summary>
        static int CollectionCost(CollectionExpression c, TinyType target)
        {
            if (!target.IsCollection) return -1;
            if (c.Elements.Count == 0) return 1;
            bool pairs = PairItems(c, target);
            if ((c.Keys != null) != (target.kind == TypeKind.Map || pairs)) return -1;
            TinyType keyType = pairs ? target.ElementType.KeyType : target.KeyType;
            TinyType valueType = pairs ? target.ElementType.ElementType : target.ElementType;
            int total = 1;
            for (int i = 0; i < c.Elements.Count; i++)
            {
                int cost = ConversionCost(c.Elements[i], valueType);
                if (cost < 0) return -1;
                total += cost;
                if (c.Keys == null) continue;
                cost = ConversionCost(c.Keys[i], keyType);
                if (cost < 0) return -1;
                total += cost;
            }
            return total;
        }

        /// <summary>["a": 1, "b": 2] made into a list or set of pairs rather than a map.</summary>
        static bool PairItems(CollectionExpression c, TinyType target) =>
            c.Keys != null && target.kind != TypeKind.Map && target.IsCollection && target.ElementType.kind == TypeKind.Pair;

        static int BestConstructor(VectorExpression v, TinyType target, out ConstructorSymbol best)
        {
            best = null;
            int bestCost = -1;
            foreach (ConstructorSymbol ctor in target.Constructors)
            {
                if (ctor.parameters.Length != v.Elements.Count) continue;
                int total = 1;
                for (int i = 0; i < ctor.parameters.Length && total >= 0; i++)
                {
                    int c = ConversionCost(v.Elements[i], ctor.parameters[i]);
                    total = c < 0 ? -1 : total + c;
                }
                if (total < 0) continue;
                if (bestCost < 0 || total < bestCost)
                {
                    best = ctor;
                    bestCost = total;
                }
            }
            return bestCost;
        }

        static void ApplyConversion(Expression e, TinyType target)
        {
            if (e.Type == null || e.Type.IsError || target.IsError) return;
            if (e.Type.IsUntyped)
            {
                if (e is VectorExpression v)
                {
                    BestConstructor(v, target, out ConstructorSymbol ctor);
                    if (ctor == null) return;
                    v.Constructor = ctor;
                    for (int i = 0; i < v.Elements.Count; i++) ApplyConversion(v.Elements[i], ctor.parameters[i]);
                }
                else if (e is CollectionExpression col)
                {
                    if (!target.IsCollection) return;
                    bool pairs = PairItems(col, target);
                    foreach (Expression el in col.Elements) ApplyConversion(el, pairs ? target.ElementType.ElementType : target.ElementType);
                    if (col.Keys != null)
                        foreach (Expression k in col.Keys) ApplyConversion(k, pairs ? target.ElementType.KeyType : target.KeyType);
                }
                else if (e is PairExpression p)
                {
                    if (target.kind != TypeKind.Pair) return;
                    ApplyConversion(p.Key, target.KeyType);
                    ApplyConversion(p.Value, target.ElementType);
                }
                else if (e is ConditionalExpression c)
                {
                    ApplyConversion(c.WhenTrue, target);
                    ApplyConversion(c.WhenFalse, target);
                }
                e.Type = target;
            }
            e.ConvertedType = target;
        }

        /// <summary>Converts e to target (reporting why it can't) and returns its type, target or the error type.</summary>
        TinyType ConvertTo(Expression e, TinyType target)
        {
            Convert(e, target);
            return e.Type == target ? target : TinyType.error;
        }

        /// <summary>Converts e to target, or reports why it can't.</summary>
        void Convert(Expression e, TinyType target)
        {
            if (e.Type.IsError || target.IsError) return;
            if (!RequireValue(e)) return;
            if (target == TinyType.any && !RequireTyped(e)) return;
            if (ConversionCost(e, target) >= 0)
            {
                ApplyConversion(e, target);
                return;
            }
            if (e is CollectionExpression col)
            {
                ConvertCollection(col, target);
                return;
            }
            if (e is PairExpression pair)
            {
                if (target.kind != TypeKind.Pair)
                    Error(e.Span, $"A pair literal (key: value) can't be {Article(target)}");
                else
                {
                    Convert(pair.Key, target.KeyType);
                    Convert(pair.Value, target.ElementType);
                }
                e.Type = e.ConvertedType = TinyType.error;
                return;
            }
            if (e.Type == TinyType.untypedVector)
            {
                if (target.kind == TypeKind.Pair)
                    Error(e.Span, "A pair is written key: value, for example \"a\": 1, not (key, value)");
                else if (e is VectorExpression v && target.Constructors.Count > 0)
                    Error(e.Span, $"Can't make {Article(target)} from this vector literal of {v.Elements.Count} values");
                else
                    Error(e.Span, $"A vector literal can't be {Article(target)}");
                return;
            }
            if (e.Type == TinyType.@float && target == TinyType.@int)
                Error(e.Span, "Cannot convert float to int: there is no automatic rounding (use (int) or Round)");
            else
                Error(e.Span, $"Cannot convert {e.Type.name} to {target.name}");
        }

        /// <summary>A collection literal that doesn't fit: says which item doesn't.</summary>
        void ConvertCollection(CollectionExpression c, TinyType target)
        {
            if (!target.IsCollection)
                Error(c.Span, $"A [ ] literal can't be {Article(target)}");
            else if (c.Keys != null && target.kind != TypeKind.Map && target.ElementType.kind != TypeKind.Pair)
                Error(c.Span, $"'key: value' items make a map or a collection of pairs, not {Article(target)}");
            else if (c.Keys == null && target.kind == TypeKind.Map)
                Error(c.Span, "A map literal has 'key: value' items, for example [\"a\": 1, \"b\": 2]");
            else
            {
                bool pairs = PairItems(c, target);
                for (int i = 0; i < c.Elements.Count; i++)
                {
                    Convert(c.Elements[i], pairs ? target.ElementType.ElementType : target.ElementType);
                    if (c.Keys != null) Convert(c.Keys[i], pairs ? target.ElementType.KeyType : target.KeyType);
                }
            }
            c.Type = c.ConvertedType = TinyType.error;
        }

        static string Article(TinyType t)
        {
            string n = t.name;
            if (n.Length == 0) return n;
            char c = char.ToLowerInvariant(n[0]);
            bool vowel = c == 'a' || c == 'e' || c == 'i' || c == 'o' || c == 'u';
            return (vowel ? "an " : "a ") + n;
        }
    }
}
