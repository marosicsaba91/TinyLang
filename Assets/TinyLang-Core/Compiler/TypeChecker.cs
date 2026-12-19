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
        public static bool RunsOverTime(this ScriptKind kind) => kind is ScriptKind.Coroutine or ScriptKind.Event;
    }

    public sealed class CompileOptions
    {
        public ScriptKind kind = ScriptKind.Method;
        /// <summary>When set, the in rows must have exactly these types, by position.</summary>
        public IReadOnlyList<TinyType> expectedInputs;
        /// <summary>When set, the out rows must have exactly these types, by position.</summary>
        public IReadOnlyList<TinyType> expectedOutputs;
        /// <summary>The C# names of the expected inputs / outputs (null where one has none), for the signature errors.</summary>
        public IReadOnlyList<string> expectedInputNames, expectedOutputNames;
        /// <summary>Warn about local variables whose value is never read.</summary>
        public bool warnUnusedVariables = true;
    }

    /// <summary>
    /// Resolves names and types and fills the bound fields of the syntax tree. Checks
    /// declare-before-use, no shadowing (of globals, types or outer variables), block scoping,
    /// coroutine-only waits / fork / blocking calls, and type mismatches.
    /// </summary>
    public sealed class TypeChecker
    {
        sealed class Scope(Scope parent)
        {
            public readonly Scope parent = parent;
            public readonly int depth = parent == null ? 0 : parent.depth + 1;
            public readonly Dictionary<string, VariableSymbol> variables = new();
            public readonly List<VariableSymbol> inOrder = [];
        }

        readonly LanguageSchema _schema;
        readonly CompileOptions _options;
        readonly DiagnosticBag _diagnostics;
        readonly HashSet<string> _allDeclaredNames = [];
        readonly HashSet<string> _endedScopeNames = [];
        // Names used where they were not visible: no "never used" warning on top of that error.
        readonly HashSet<string> _unresolvedNames = [];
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
        readonly List<ForkExpression> _forks = [];
        VariableSymbol _progress;
        VariableSymbol _subscribers;
        Script _script;
        /// <summary>The 'return value' statements: bound to the out row once every row is declared.</summary>
        readonly List<ReturnStatement> _valueReturns = [];
        /// <summary>The collections of the 'for … in' loops being checked: their bodies can't change them.</summary>
        readonly List<Expression> _iterated = [];
        /// <summary>The loops around the statement being checked, inside the innermost fork block (a fork block starts at 0).</summary>
        int _loops;
        /// <summary>The loop counts outside the fork blocks being checked, innermost last.</summary>
        readonly List<int> _loopsOutsideForks = [];

        /// <summary>The built-in float each flow (the main code and every fork) reports its progress in.</summary>
        public const string progressName = "prog";

        /// <summary>A TinyEvent's built-in read-only int: how many C# listeners it has.</summary>
        public const string subscribersName = "subscribers";

        public readonly List<VariableSymbol> inputs = [];
        public readonly List<VariableSymbol> outputs = [];
        public readonly List<VariableSymbol> refs = [];
        public readonly List<VariableSymbol> variables = [];

        public TypeChecker(LanguageSchema schema, CompileOptions options, DiagnosticBag diagnostics)
        {
            _schema = schema;
            _options = options ?? new CompileOptions();
            _diagnostics = diagnostics;
        }

        bool IsCoroutine => _options.kind.RunsOverTime();

        string OnlyOverTime(string subject) => _options.kind == ScriptKind.Observable
            ? subject + " not allowed in a TinyObservable: it runs at once, whenever its links change"
            : subject + " only allowed in a TinyCoroutine";

        void Error(TextSpan span, string message) => _diagnostics.Error(span, message);

        // ---- Script -------------------------------------------------------------------------

        public void Check(Script script)
        {
            foreach (HeaderRow row in script.header)
                if (row.name != null) _allDeclaredNames.Add(row.name.text);
            CollectDeclaredNames(script.statements);

            _script = script;
            _progress = new VariableSymbol(progressName, TinyType.@float, VariableKind.Progress, new TextSpan(0, 0, 1, 1), false, 0);
            script.progress = _progress;
            if (_options.kind == ScriptKind.Event)
            {
                _subscribers = new VariableSymbol(subscribersName, TinyType.@int, VariableKind.Subscribers, new TextSpan(0, 0, 1, 1), false, 0) { IsReadOnly = true };
                script.subscribers = _subscribers;
            }

            // A row is declared at its own line, like a local: a line above it can't use it yet.
            _scope = new Scope(null);
            foreach (Statement s in script.statements) CheckStatement(s);
            BindValueReturns();
            CheckSignature(script);
            PopScope();
            List<(ForkExpression fork, VariableSymbol task)> unjoined = CheckForkJoins(script.statements);
            if (_options.kind == ScriptKind.Event) ReportUnjoined(unjoined, "main code");
            Allocations.Check(script, _diagnostics);
            if (_options.kind == ScriptKind.Event && !Waits(script.statements, null))
                Error(script.statements.Count > 0 ? script.statements[^1].span : new TextSpan(0, 0, 1, 1),
                    "A TinyEvent starts its main code over after each pass, so every way through it must wait (a wait outside forks): here it can reach its end without one");
        }

        /// <summary>A TinyEvent waits for its forks explicitly: each needs a task variable that its block waits for (wait all) or stops before it ends.</summary>
        void ReportUnjoined(List<(ForkExpression fork, VariableSymbol task)> forks, string block)
        {
            foreach ((ForkExpression fork, VariableSymbol task) in forks)
            {
                TextSpan at = new(fork.span.Start, 4, fork.span.Line, fork.span.Column);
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
                    case Statement { waitCall: not null }:
                        return true;
                    case IfStatement i:
                    {
                        bool all = i.@else != null && Waits(i.@else.statements, loop);
                        foreach (IfBranch b in i.branches) all &= b.body != null && Waits(b.body.statements, loop);
                        if (all) return true;
                        break;
                    }
                    case WhileStatement { condition: LiteralExpression { kind: LiteralKind.Bool, value: true } } w:
                        if (EndlessLoopWaits(w.body)) return true;
                        break;
                    case ForStatement { collection: null, condition: null } f:
                        if (EndlessLoopWaits(f.body)) return true;
                        break;
                    case WhileStatement w:
                        if (w.body != null) Waits(w.body.statements, new LoopExit());
                        break;
                    case ForStatement f:
                        if (f.body != null) Waits(f.body.statements, new LoopExit());
                        break;
                    case BreakStatement _:
                        if (loop != null) loop.breaksEarly = true;
                        return true;
                    case ContinueStatement _:
                        return true;
                    case ReturnStatement _:
                        Error(s.span, "A TinyEvent starts over when its code ends, so every way to a 'return' must wait first");
                        return true;
                }
            }
            return false;
        }

        /// <summary>An endless loop goes on only through a 'break': true when none is reached without a wait.</summary>
        bool EndlessLoopWaits(Block body)
        {
            LoopExit exit = new();
            if (body != null) Waits(body.statements, exit);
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
            var outer = enclosing == null ? new List<(ForkExpression fork, VariableSymbol task)>() : new List<(ForkExpression fork, VariableSymbol task)>(enclosing);
            foreach (Statement s in statements)
            {
                switch (s)
                {
                    case VariableDeclaration { initializer: ForkExpression f } d:
                        AddFork(pending, f, d.symbol);
                        break;
                    case Assignment { value: ForkExpression f } a:
                        AddFork(pending, f, a.symbol);
                        break;
                    case ExpressionStatement { expression: ForkExpression f }:
                        AddFork(pending, f, null);
                        break;
                    case ExpressionStatement { expression: CallExpression call }:
                        Unpend(p => p.task != null && Joins(call, p.task));
                        break;
                    case StopStatement st:
                        Unpend(p => p.task != null && st.tasks.Exists(t => t is NameExpression n && n.variable == p.task));
                        break;
                    case Statement { waitCall: not null } w: // "prog = wait all t"
                        Unpend(p => p.task != null && Joins(w.waitCall, p.task));
                        break;
                    case IfStatement i:
                    {
                        List<(ForkExpression fork, VariableSymbol task)> open =
                        [
	                        .. pending,
	                        .. outer
                        ];
                        foreach (IfBranch b in i.branches)
                            if (b.body != null) pending.AddRange(CheckForkJoins(b.body.statements, open));
                        if (i.@else != null) pending.AddRange(CheckForkJoins(i.@else.statements, open));
                        break;
                    }
                    case BreakStatement _:
                    case ContinueStatement _:
                        // Leaving the round here would skip the joins below it.
                        foreach ((ForkExpression _, VariableSymbol task) in pending.Concat(outer))
                            if (task != null)
                                Error(s.span, $"'{(s is BreakStatement ? "break" : "continue")}' would leave the loop's round while the fork of '{task.name}' may still run: wait for it (wait all) or stop it before this line");
                        break;
                    case ReturnStatement _ when _options.kind == ScriptKind.Event:
                        foreach ((ForkExpression _, VariableSymbol task) in pending.Concat(outer))
                            if (task != null)
                                Error(s.span, $"'return' would end the TinyEvent's pass while the fork of '{task.name}' may still run: wait for it (wait all) or stop it before this line");
                        break;
                    case WhileStatement w:
                        if (w.body != null) LoopBody(w.body);
                        break;
                    case ForStatement fo:
                        if (fo.body != null) LoopBody(fo.body);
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
                foreach ((ForkExpression fork, VariableSymbol task) in CheckForkJoins(body.statements))
                {
                    var at = new TextSpan(fork.span.Start, 4, fork.span.Line, fork.span.Column);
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
            if (fork.body != null)
            {
                List<(ForkExpression fork, VariableSymbol task)> unjoined = CheckForkJoins(fork.body.statements);
                if (_options.kind == ScriptKind.Event) ReportUnjoined(unjoined, "fork block");
            }
            pending.Add((fork, task));
        }

        /// <summary>wait all .., t, .., or wait until t / wait until t &amp; ...: the task has ended after this call.</summary>
        static bool Joins(CallExpression call, VariableSymbol task)
        {
            FunctionSymbol fn = call.function;
            if (fn == null || !fn.isIntrinsic) return false;
            switch (fn.name)
            {
                case "all":
                    foreach (Expression arg in call.arguments)
                        if (arg is NameExpression n && n.variable == task) return true;
                    return false;
                case "until":
                    return call.arguments.Count == 1 && ConjunctionNames(call.arguments[0], task);
                default:
                    return false;
            }
        }

        static bool ConjunctionNames(Expression e, VariableSymbol task)
        {
            if (e is NameExpression n) return n.variable == task;
            if (e is BinaryExpression { @operator: BinaryOperator.And, operatorFunction: null } b)
                return ConjunctionNames(b.left, task) || ConjunctionNames(b.right, task);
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
                    _allDeclaredNames.Add(d.name.text);
                    if (d.initializer is ForkExpression { body: not null } df) CollectDeclaredNames(df.body.statements);
                    break;
                case Assignment a:
                    if (a.value is ForkExpression { body: not null } af) CollectDeclaredNames(af.body.statements);
                    break;
                case ExpressionStatement e:
                    if (e.expression is ForkExpression { body: not null } ef) CollectDeclaredNames(ef.body.statements);
                    break;
                case IfStatement i:
                    foreach (IfBranch b in i.branches) CollectDeclaredNames(b.body.statements);
                    if (i.@else != null) CollectDeclaredNames(i.@else.statements);
                    break;
                case WhileStatement w:
                    CollectDeclaredNames(w.body.statements);
                    break;
                case ForStatement f:
                    if (f.initializer != null) CollectDeclaredNames(f.initializer);
                    if (f.keyName != null) _allDeclaredNames.Add(f.keyName.text);
                    if (f.valueName != null) _allDeclaredNames.Add(f.valueName.text);
                    if (f.body != null) CollectDeclaredNames(f.body.statements);
                    break;
            }
        }

        void CheckHeaderRow(HeaderRow row)
        {
            TinyType type = ResolveType(row.typeName);
            string side = row.isOutput ? "out" : "in";
            Expression value = row.@default;
            if (value != null)
            {
                if (!IsDefaultLiteral(value))
                {
                    Error(value.span, $"An {side} default must be a literal, such as 3, true, \"text\", (1, 2), [1, 2] or Element.Fire");
                    CheckExpression(value);
                }
                else
                {
                    CheckExpression(value);
                    Convert(value, type);
                }
            }

            VariableSymbol v = Declare(row.name, type, row.isOutput ? VariableKind.Output : VariableKind.Input, false);
            row.symbol = v;
            List<VariableSymbol> rows = row.isOutput ? outputs : inputs;
            row.index = rows.Count;
            rows.Add(v);
        }

        /// <summary>A literal, where an enum value (Element.Fire) counts as one too, also inside a collection literal.</summary>
        bool IsDefaultLiteral(Expression e)
        {
            if (e is MemberExpression { isShorthand: true }) return true;
            if (e is MemberExpression { @object: NameExpression n })
                return FindVariable(n.name.text) == null && _schema.FindGlobal(n.name.text) == null && _schema.FindType(n.name.text)?.kind == TypeKind.Enum;
            if (e is PairExpression p) return IsDefaultLiteral(p.key) && IsDefaultLiteral(p.value);
            if (!(e is CollectionExpression c)) return IsLiteral(e);
            foreach (Expression el in c.elements)
                if (!IsDefaultLiteral(el)) return false;
            if (c.keys != null)
                foreach (Expression k in c.keys)
                    if (!IsDefaultLiteral(k)) return false;
            return true;
        }

        internal static bool IsLiteral(Expression e)
        {
            if (e is LiteralExpression) return true;
            if (e is PairExpression p) return IsLiteral(p.key) && IsLiteral(p.value);
            if (e is VectorExpression v)
            {
                foreach (Expression el in v.elements)
                    if (!(el is LiteralExpression lit) || (lit.kind != LiteralKind.Int && lit.kind != LiteralKind.Float))
                        return false;
                return true;
            }
            if (e is CollectionExpression c)
            {
                foreach (Expression el in c.elements)
                    if (!IsLiteral(el)) return false;
                if (c.keys != null)
                    foreach (Expression k in c.keys)
                        if (!IsLiteral(k)) return false;
                return true;
            }
            return false;
        }

        /// <summary>'return value' gives the value to the script's only out row (which may stand below it).</summary>
        void BindValueReturns()
        {
            IReadOnlyList<TinyType> expected = _options.expectedOutputs;
            if (_valueReturns.Count > 0 && outputs.Count == 0 && expected?.Count == 1)
            {
                // No out row: the C# signature's only output takes the value, named after its C# name, or 'out' (a keyword: no clash).
                string name = _options.expectedOutputNames is { Count: > 0 } names && !string.IsNullOrEmpty(names[0]) ? names[0] : "out";
                TextSpan at = _valueReturns[0].span;
                var v = new VariableSymbol(name, expected[0], VariableKind.Output, at, false, 0);
                variables.Add(v);
                outputs.Add(v);
                _script.result = new HeaderRow { isOutput = true, name = new NameToken(name, at), symbol = v, span = at };
            }

            foreach (ReturnStatement r in _valueReturns)
            {
                if (outputs.Count != 1)
                {
                    Error(r.value.span, outputs.Count > 1
                        ? $"'return' with a value works only with one output, and this script has {outputs.Count}: set them, then write 'return' alone"
                        : expected == null ? "'return' with a value needs an out row, or a C# signature with one output"
                        : $"'return' with a value needs one output, but the C# signature has {expected.Count}");
                    continue;
                }
                r.output = outputs[0];
                if (!r.value.type.IsError && RequireValue(r.value)) Convert(r.value, r.output.type);
            }
        }

        void CheckSignature(Script script)
        {
            CheckSignatureSide(script, false, _options.expectedInputs, _options.expectedInputNames);
            CheckSignatureSide(script, true, _options.expectedOutputs, _options.expectedOutputNames);
        }

        void CheckSignatureSide(Script script, bool output, IReadOnlyList<TinyType> expected, IReadOnlyList<string> names)
        {
            if (expected == null) return;
            string side = output ? "out" : "in";
            List<HeaderRow> rows = [];
            foreach (HeaderRow r in script.header)
                if (r.isOutput == output) rows.Add(r);
            if (output && script.result != null) rows.Add(script.result);

            for (int i = 0; i < expected.Count || i < rows.Count; i++)
            {
                string name = names != null && i < names.Count ? names[i] : null;
                if (i >= rows.Count)
                {
                    TextSpan span = rows.Count > 0 ? rows[rows.Count - 1].span : new TextSpan(0, 0, 1, 1);
                    Error(span, $"Missing signature variable: {side} {expected[i]?.name ?? "?"}{(string.IsNullOrEmpty(name) ? "" : " " + name)}");
                    continue;
                }
                if (i >= expected.Count)
                {
                    Error(rows[i].span, $"Extra signature variable: the C# signature has {expected.Count} {(output ? "output" : "input")}{(expected.Count == 1 ? "" : "s")}");
                    continue;
                }
                TinyType want = expected[i];
                TinyType got = rows[i].symbol != null ? rows[i].symbol.type : TinyType.error;
                if (got.IsError || want == null || got == want) continue;
                Error(rows[i].typeName.span, $"Wrong signature variable: the {Ordinal(i + 1)} {(output ? "output" : "input")}'s type should be {want.name}{(string.IsNullOrEmpty(name) ? "" : $" ({name})")} instead of {got.name}");
            }
        }

        /// <summary>1st, 2nd, 3rd, 4th ... 11th, 12th, 13th ... 21st.</summary>
        static string Ordinal(int n)
        {
            int last2 = n % 100;
            if (last2 is >= 11 and <= 13) return n + "th";
            switch (n % 10)
            {
                case 1: return n + "st";
                case 2: return n + "nd";
                case 3: return n + "rd";
                default: return n + "th";
            }
        }

        // ---- Scopes and names ---------------------------------------------------------------

        void PushScope() => _scope = new Scope(_scope);

        void PopScope()
        {
            foreach (VariableSymbol v in _scope.inOrder)
            {
                if (_scope.parent != null) _endedScopeNames.Add(v.name);
                if (_options.warnUnusedVariables && v.kind == VariableKind.Local && !v.IsRead && !v.type.IsError && !_unresolvedNames.Contains(v.name))
                    _diagnostics.Warning(v.declarationSpan, $"'{v.name}' is never used");
            }
            _scope = _scope.parent;
        }

        VariableSymbol FindVariable(string name)
        {
            for (Scope s = _scope; s != null; s = s.parent)
                if (s.variables.TryGetValue(name, out VariableSymbol v)) return v;
            return name == progressName ? _progress : name == subscribersName ? _subscribers : null;
        }

        /// <summary>A use of 'prog': it belongs to the innermost fork, or to the main code.</summary>
        void UseProgress(TextSpan at)
        {
            if (!IsCoroutine)
            {
                if (_suppressCoroutineErrors == 0) Error(at, "'prog' is only for a TinyCoroutine");
                return;
            }
            if (_forks.Count > 0) _forks[_forks.Count - 1].usesProgress = true;
            else if (_script != null) _script.usesProgress = true;
        }

        TinyType ResolveType(NameToken name)
        {
            if (name.arguments != null || LanguageSchema.IsGenericName(name.text)) return ResolveCollectionType(name);
            TinyType t = _schema.FindType(name.text);
            if (t != null) return t;
            if (name.text == "void")
                Error(name.span, "'void' is not a variable type");
            else if (name.text == "var")
                Error(name.span, "'var' is not supported: write the type, for example int or float");
            else if (name.text == "double")
                Error(name.span, "Unknown type 'double': TinyLang uses float");
            else
                Error(name.span, $"Unknown type '{name.text}'");
            return TinyType.error;
        }

        /// <summary>list&lt;T&gt;, set&lt;T&gt;, map&lt;K, V&gt;, pair&lt;K, V&gt; or state&lt;T&gt;.</summary>
        TinyType ResolveCollectionType(NameToken name)
        {
            int open = name.text.IndexOf('<');
            string kind = open < 0 ? name.text : name.text.Substring(0, open);
            if (LanguageSchema.OldCollectionName(kind) is string lower)
            {
                Error(name.span, $"The collections are lowercase: write {lower + name.text.Substring(kind.Length)}");
                kind = lower;
            }
            if (!LanguageSchema.IsGenericName(kind))
            {
                Error(name.span, $"'{kind}' has no type arguments: only list<T>, set<T>, map<K, V>, pair<K, V> and state<T> have");
                return TinyType.error;
            }
            int want = kind is "map" or "pair" ? 2 : 1;
            if ((name.arguments?.Length ?? 0) != want)
            {
                Error(name.span, want == 2 ? $"A {kind} needs its key and value types, for example {kind}<string, int>"
                    : kind == "state" ? "A state needs its value type, for example state<bool>" : $"A {kind} needs its item type, for example {kind}<int>");
                return TinyType.error;
            }
            var args = new TinyType[want];
            for (int i = 0; i < want; i++)
            {
                args[i] = ResolveType(name.arguments[i]);
                if (args[i].IsError) return TinyType.error;
            }
            switch (kind)
            {
                case "state":
                    if (LanguageSchema.CanBeState(args[0])) return _schema.StateOf(args[0]);
                    Error(name.span, $"A state can't hold {Article(args[0])}");
                    return TinyType.error;
                case "list": return _schema.ListOf(args[0]);
                case "set": return _schema.SetOf(args[0]);
                case "pair": return _schema.PairOf(args[0], args[1]);
                default: return _schema.MapOf(args[0], args[1]);
            }
        }

        /// <param name="check">False for a name the code can't write, such as the hidden pair of for (K k, V v in map).</param>
        VariableSymbol Declare(NameToken name, TinyType type, VariableKind kind, bool isRef, bool check = true)
        {
            var v = new VariableSymbol(name.text, type, kind, name.span, isRef, _scope.depth);
            bool ok = true;
            if (!check)
            {
                // no name rules: the code can't write it, so it can't clash
            }
            else if (Lexer.IsKeyword(name.text))
            {
                ok = false; // already reported by the parser
            }
            else if (name.text == progressName)
            {
                Error(name.span, "'prog' is built in: the main code and every fork have their own, to report how far they are (0..1)");
                ok = false;
            }
            else if (_subscribers != null && name.text == subscribersName)
            {
                Error(name.span, "'subscribers' is built in: how many C# listeners the TinyEvent has");
                ok = false;
            }
            else if (_schema.FindType(name.text) != null || LanguageSchema.IsGenericName(name.text))
            {
                Error(name.span, $"'{name.text}' is a type name and can't be used as a variable name");
                ok = false;
            }
            else if (_schema.FindGlobal(name.text) != null)
            {
                Error(name.span, $"'{name.text}' is already a global of this language");
                ok = false;
            }
            else
            {
                VariableSymbol existing = FindVariable(name.text);
                if (existing != null)
                {
                    if (_scope.variables.ContainsKey(name.text))
                        Error(name.span, $"'{name.text}' is already declared on line {existing.declarationSpan.Line}");
                    else
                        Error(name.span, $"'{name.text}' is already declared in an outer block on line {existing.declarationSpan.Line}; a name always means one variable");
                    ok = false;
                }
            }
            if (ok)
            {
                _scope.variables.Add(v.name, v);
                _scope.inOrder.Add(v);
                variables.Add(v);
                if (isRef && kind == VariableKind.Local) refs.Add(v);
            }
            return v;
        }

        void ReportUnknownName(NameToken name)
        {
            string n = name.text;
            _unresolvedNames.Add(n);
            TinyType type = _schema.FindType(n);
            if (type is { kind: TypeKind.Enum })
                Error(name.span, $"'{n}' is a type, not a value: write one of its values, like {n}.{type.EnumNames[0]}");
            else if (_schema.FindFunctions(n).Count > 0)
                Error(name.span, $"'{n}' is a function: call it with ( )");
            else if (_schema.FindType(n) != null)
                Error(name.span, $"'{n}' is a type, not a value");
            else if (_endedScopeNames.Contains(n))
                Error(name.span, $"'{n}' is not visible here: it was declared inside a block that has ended");
            else if (_allDeclaredNames.Contains(n))
                Error(name.span, $"'{n}' is used before it is declared");
            else
                Error(name.span, $"Unknown name '{n}'");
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
                    case VariableDeclaration { compound: null, initializer: not null } d when !(d.initializer is ForkExpression):
                    case Assignment { @operator: AssignmentOperator.Assign } a when !(a.value is ForkExpression):
                    case ExpressionStatement _:
                        _waitHost = statement;
                        break;
                    case Assignment _:
                    case VariableDeclaration { compound: not null }:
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
                    case RowStatement r: CheckRow(r.row); break;
                    case StopStatement st: CheckStop(st); break;
                    case BreakStatement _: CheckLoopJump(statement, "break"); break;
                    case ContinueStatement _: CheckLoopJump(statement, "continue"); break;
                    case LogStatement l:
                        CheckExpression(l.value);
                        if (!l.value.type.IsError && RequireValue(l.value)) RequireTyped(l.value);
                        break;
                    case InvokeStatement _:
                        if (_options.kind != ScriptKind.Event) Error(statement.span, "'invoke' is only allowed in a TinyEvent");
                        break;
                    case ReturnStatement { value: not null } r:
                        CheckExpression(r.value);
                        _valueReturns.Add(r);
                        break;
                    case ReturnStatement _:
                    case ErrorStatement _: break;
                }
                if (statement.waitCall != null) CheckWaitStatement(statement);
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
                case VariableDeclaration d: Calls(d.initializer, calls); break;
                case Assignment a: Calls(a.@object, calls); Calls(a.index, calls); Calls(a.value, calls); break;
                case TupleAssignment t:
                    Calls(t.value, calls);
                    foreach (Assignment a in t.targets) { Calls(a.@object, calls); Calls(a.index, calls); }
                    break;
                case ExpressionStatement e:
                    Calls(e.expression, calls);
                    if (e.expression is CallExpression top && top != s.waitCall && top.function != null)
                    {
                        Error(top.name.span, $"'{top.name.text}' can't take a wait: the statement runs again on every frame of the wait. Wait first, on a line of its own");
                        return;
                    }
                    break;
            }
            foreach (CallExpression c in calls)
                if (c != s.waitCall && c.function != null && c.function.returnType == TinyType.@void)
                    Error(c.name.span, $"'{c.name.text}' can't be in the statement of a wait: the statement runs again on every frame of the wait");
        }

        static void Calls(Expression e, List<CallExpression> into)
        {
            switch (e)
            {
                case CallExpression c:
                    into.Add(c);
                    foreach (Expression a in c.arguments) Calls(a, into);
                    break;
                case MemberExpression m: Calls(m.@object, into); break;
                case UnaryExpression u: Calls(u.operand, into); break;
                case BinaryExpression b: Calls(b.left, into); Calls(b.right, into); break;
                case ConditionalExpression c:
                    Calls(c.condition, into);
                    Calls(c.whenTrue, into);
                    Calls(c.whenFalse, into);
                    break;
                case VectorExpression v:
                    foreach (Expression el in v.elements) Calls(el, into);
                    break;
                case PairExpression p: Calls(p.key, into); Calls(p.value, into); break;
                case CollectionExpression col:
                    foreach (Expression el in col.elements) Calls(el, into);
                    if (col.keys != null)
                        foreach (Expression k in col.keys) Calls(k, into);
                    break;
                case IndexExpression ix: Calls(ix.@object, into); Calls(ix.index, into); break;
            }
        }

        /// <summary>
        /// A row's line declares its variable. A computed out value is checked first, like a local's
        /// initializer, so it sees only what is declared above the row.
        /// </summary>
        void CheckRow(HeaderRow row)
        {
            Expression computed = row.computed;
            bool fork = computed is ForkExpression;
            if (fork) Error(computed.span, "An out row's value can't be a fork");
            else if (computed != null) CheckExpression(computed);
            CheckHeaderRow(row);
            if (computed != null && !fork && row.symbol != null) Convert(computed, row.symbol.type);
        }

        void CheckBlock(Block block)
        {
            if (block == null) return;
            PushScope();
            foreach (Statement s in block.statements) CheckStatement(s);
            PopScope();
        }

        void CheckDeclaration(VariableDeclaration d)
        {
            TinyType type = ResolveType(d.typeName);
            bool isRef = d.isRef;
            Expression init = d.initializer;
            if (isRef && !type.IsError && !IsRefType(type))
                Error(d.typeName.span, $"A link row needs a reference type, or a list, set or map of one (a map's keys string, int or an enum), but '{type.name}' is not one");
            if (init is ForkExpression fork)
            {
                // Declared first, so the fork block can stop its own task: "task t = fork" … "stop t".
                d.symbol = Declare(d.name, type, VariableKind.Local, isRef);
                CheckFork(fork);
                if (!type.IsError && type != TinyType.task)
                    Error(d.typeName.span, $"'fork' gives a task, so '{d.name.text}' must be declared as 'task', not '{type.name}'");
                return;
            }
            else if (init != null)
            {
                // Declared first, so the value may use the variable itself: "int n = n + 1" reads the value
                // it keeps (from its last time in scope, or the last run; default(T) at first).
                d.symbol = Declare(d.name, type, VariableKind.Local, isRef);
                CheckExpression(init);
                Convert(init, type);
                return;
            }
            d.symbol = Declare(d.name, type, VariableKind.Local, isRef);
            // "int o += g": declared first, then checked like the assignment "o += g".
            if (d.compound != null) CheckAssignment(d.compound);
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
                    return t.ElementType.kind == TypeKind.Reference && key is TypeKind.String or TypeKind.Int or TypeKind.Enum;
                default: return false;
            }
        }

        /// <summary>A TinyObservable runs again when its links change, so it only reads them: no value, property or void method of one.</summary>
        void CheckLinkUnchanged(VariableSymbol v, TextSpan at)
        {
            if (v is { isRef: true } && _options.kind == ScriptKind.Observable)
                Error(at, $"A TinyObservable only reads its links: it can't change '{v.name}'");
        }

        /// <summary>Records what the code does with a state on the variable it comes from: its object must allow that.</summary>
        static void UseState(Expression e, StateAccess use)
        {
            VariableSymbol v = RootVariable(e);
            if (v != null) v.StateUse |= use;
        }

        /// <summary>The variable an object expression starts from (v, v.a.b, v[i]), or null.</summary>
        static VariableSymbol RootVariable(Expression e) => e switch
        {
            NameExpression n => n.variable,
            MemberExpression m => RootVariable(m.@object),
            IndexExpression ix => RootVariable(ix.@object),
            _ => null,
        };

        /// <summary>A link collection is set in the Inspector: the code can read it, not change it.</summary>
        void CheckNotRef(Expression collection, TextSpan at)
        {
            if (collection is NameExpression { variable.isRef: true } n)
                Error(at, $"'{n.name.text}' is a link row: its items are set in the Inspector, and the code can't change them");
        }

        void CheckAssignment(Assignment a)
        {
            TinyType targetType = a.index != null ? CheckIndex(a.@object, a.index) : a.@object != null ? CheckPropertyTarget(a) : CheckValueTarget(a);
            if (a.index != null)
            {
                CheckNotIterated(a.@object, a.index.span);
                CheckNotRef(a.@object, a.index.span);
            }

            Expression value = a.value;
            if (value is ForkExpression fork)
            {
                CheckFork(fork);
                if (a.@operator != AssignmentOperator.Assign)
                    Error(a.operatorSpan, "A fork can only be assigned with '='");
                else if (a.@object != null)
                    Error(fork.span, "A fork can only be assigned to a variable");
                else if (!targetType.IsError && targetType != TinyType.task)
                    Error(fork.span, $"'fork' gives a task, but '{a.target.text}' is {Article(targetType)}");
                return;
            }

            if (a.@operator is AssignmentOperator.Increment or AssignmentOperator.Decrement)
            {
                value.type = value.convertedType = TinyType.@int;
                if (!targetType.IsError && targetType != TinyType.@int && targetType != TinyType.@float)
                    Error(a.operatorSpan, $"'{(a.@operator == AssignmentOperator.Increment ? "++" : "--")}' works only on int and float variables, but '{a.target.text}' is {Article(targetType)}");
                return;
            }

            if (value.type == null) CheckExpression(value);
            if (a.@operator == AssignmentOperator.Assign)
            {
                Convert(value, targetType);
                return;
            }

            if (targetType.IsError || value.type.IsError) return;
            if (!RequireValue(value)) return;

            if (a.@operator == AssignmentOperator.Add && targetType == TinyType.@string)
            {
                if (!RequireTyped(value)) return;
                value.convertedType = value.type;
                a.isStringConcat = true;
                return;
            }

            var left = new NameExpression { name = a.target, span = a.target.span, type = targetType, convertedType = targetType };
            var bin = new BinaryExpression
            {
                @operator = ToBinary(a.@operator),
                operatorSpan = a.operatorSpan,
                left = left,
                right = value,
                span = a.span,
            };
            CheckBinaryOperator(bin, LanguageSchema.OperatorText(ToBinary(a.@operator)) + "=");
            a.operatorFunction = bin.operatorFunction;
            if (bin.type.IsError) return;
            if (ConversionCost(bin.type, targetType) < 0)
                Error(a.span, $"'{a.target.text} {LanguageSchema.OperatorText(ToBinary(a.@operator))}= …' gives {Article(bin.type)}, which can't be stored in {Article(targetType)} variable");
        }

        /// <summary>
        /// A variable of a state type: a value (or a compound operator) sets the state's value; another state rebinds a
        /// writable variable. A link row or a loop variable can only have its value set.
        /// </summary>
        TinyType CheckValueTarget(Assignment a)
        {
            VariableSymbol v = FindVariable(a.target.text);
            PropertySymbol p = v?.type.valueProperty;
            if (p == null || a.value is ForkExpression) return CheckVariableTarget(a);
            if (a.@operator == AssignmentOperator.Assign && !v.isRef && !v.IsReadOnly && !CheckExpression(a.value).IsError && ConversionCost(a.value, v.type) >= 0)
                return CheckVariableTarget(a);
            a.symbol = v;
            a.setsValue = true;
            v.IsRead = true; // setting the value reads the variable's state
            if (v.type.IsState) v.StateUse |= a.@operator == AssignmentOperator.Assign ? StateAccess.Set : StateAccess.GetSet;
            CheckLinkUnchanged(v, a.target.span);
            if (p.setter == null)
            {
                Error(a.target.span, $"'{a.target.text}' is {Article(v.type)}, and its value can't be set");
                return TinyType.error;
            }
            a.property = p;
            return p.type;
        }

        TinyType CheckVariableTarget(Assignment a)
        {
            VariableSymbol target = FindVariable(a.target.text);
            if (target == null)
            {
                if (_schema.FindGlobal(a.target.text) != null)
                    Error(a.target.span, $"'{a.target.text}' is a read-only global");
                else
                    ReportUnknownName(a.target);
                return TinyType.error;
            }
            a.symbol = target;
            if (target == _progress) UseProgress(a.target.span);
            if (target.isRef)
                Error(a.target.span, $"'{a.target.text}' is a link row: its object is set in the Inspector, and the code can't change it");
            if (target == _subscribers)
                Error(a.target.span, "'subscribers' counts the TinyEvent's C# listeners, and the code can't change it");
            else if (target.IsReadOnly)
                Error(a.target.span, $"'{a.target.text}' names a part of the loop's pair, and the code can't change it");
            return target.type;
        }

        /// <summary>v.x = …: a property of a value type is set on a copy that goes back into the variable, so v must be a variable.</summary>
        TinyType CheckPropertyTarget(Assignment a)
        {
            PropertySymbol p = CheckProperty(a.@object, a.target);
            if (p == null) return TinyType.error;
            if (p.setter == null)
            {
                Error(a.target.span, $"'{a.@object.type.name}.{p.name}' is read-only");
                return TinyType.error;
            }
            CheckLinkUnchanged(RootVariable(a.@object), a.target.span);
            if (a.@object.type.IsState) UseState(a.@object, a.@operator == AssignmentOperator.Assign ? StateAccess.Set : StateAccess.GetSet);
            if (a.@object.type.kind == TypeKind.Value)
            {
                if (!(a.@object is NameExpression { variable: not null } n))
                {
                    Error(a.@object.span, $"'{p.name}' can only be set on a variable: {a.@object.type.name} is a value, so this would only change a copy. Store it in a variable first");
                    return TinyType.error;
                }
                a.symbol = n.variable;
            }
            a.property = p;
            return p.type;
        }

        /// <summary>Checks obj and finds its property 'name'; reports and returns null when there is none.</summary>
        PropertySymbol CheckProperty(Expression obj, NameToken name)
        {
            if (TryBindTypeName(obj, out TinyType type))
            {
                PropertySymbol sp = type.FindStaticProperty(name.text);
                if (sp != null) return sp;
                Error(name.span, type.FindStaticMethods(name.text).Count > 0
                    ? $"'{type.name}.{name.text}' is a function: call it with ( )"
                    : $"{type.name} has no value '{name.text}'");
                return null;
            }
            TinyType t = CheckExpression(obj);
            if (t.IsError || !RequireValue(obj) || !RequireTyped(obj)) return null;
            PropertySymbol p = t.FindProperty(name.text);
            if (p != null) return p;
            if (t.FindStaticProperty(name.text) != null)
                Error(name.span, $"'{name.text}' belongs to the type: write {t.name}.{name.text}");
            else if (t.FindMethods(name.text).Count > 0)
                Error(name.span, $"'{name.text}' is a method of {t.name}: call it with ( )");
            else
                Error(name.span, $"{t.name} has no property '{name.text}'");
            return null;
        }

        /// <summary>The object of Element.Fire or Element.All(): the name of an enum type that no variable or global hides.</summary>
        bool TryBindTypeName(Expression e, out TinyType type)
        {
            type = null;
            if (!(e is NameExpression n) || FindVariable(n.name.text) != null || _schema.FindGlobal(n.name.text) != null) return false;
            TinyType t = _schema.FindType(n.name.text);
            if (t == null || t.kind != TypeKind.Enum) return false;
            n.typeName = type = t;
            n.type = n.convertedType = t;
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
            _tupleValue = t.value;
            TinyType type;
            try { type = CheckExpression(t.value); }
            finally { _tupleValue = saved; }

            IReadOnlyList<TinyType> items = type.TupleElements;
            if (!type.IsError && items == null)
                Error(t.value.span, $"(…) = needs a function that gives several values, but this gives {(type == TinyType.@void ? "nothing" : Article(type))}");
            else if (items != null && items.Count != t.count)
                Error(t.operatorSpan, $"'{(t.value is CallExpression c ? c.name.text : "This")}' gives {items.Count} values {type.name}, but there are {t.count} places for them");
            bool fits = items != null && items.Count == t.count;
            foreach (Assignment a in t.targets)
            {
                var item = (TupleItemExpression)a.value;
                item.type = item.convertedType = fits ? items[item.index] : TinyType.error;
                CheckAssignment(a);
            }
        }

        void CheckExpressionStatement(ExpressionStatement s)
        {
            switch (s.expression)
            {
                case CallExpression call:
                    CheckCall(call, true);
                    break;
                case ForkExpression fork:
                    CheckFork(fork);
                    break;
                case ErrorExpression e:
                    e.type = e.convertedType = TinyType.error;
                    break;
                default:
                    if (s.expression != null) CheckExpression(s.expression);
                    break;
            }
        }

        void CheckCondition(Expression condition, string keyword)
        {
            if (condition == null) return;
            CheckExpression(condition);
            if (condition.type.IsError) return;
            if (condition.type == TinyType.@void || ConversionCost(condition, TinyType.@bool) < 0)
            {
                Error(condition.span, $"The condition of '{keyword}' must be a bool, not {Article(condition.type)}");
                return;
            }
            ApplyConversion(condition, TinyType.@bool);
        }

        void CheckIf(IfStatement s)
        {
            foreach (IfBranch b in s.branches)
            {
                CheckCondition(b.condition, "if");
                CheckBlock(b.body);
            }
            CheckBlock(s.@else);
        }

        void CheckWhile(WhileStatement s)
        {
            CheckCondition(s.condition, "while");
            _loops++;
            CheckBlock(s.body);
            _loops--;
        }

        void CheckFor(ForStatement s)
        {
            PushScope(); // the loop variable lives here, outside the body
            if (s.collection != null) CheckForIn(s);
            else
            {
                if (s.initializer != null) CheckStatement(s.initializer, true);
                CheckCondition(s.condition, "for");
                if (s.step != null) CheckStatement(s.step, true);
            }
            if (s.collection != null) _iterated.Add(s.collection);
            _loops++;
            CheckBlock(s.body);
            _loops--;
            if (s.collection != null) _iterated.RemoveAt(_iterated.Count - 1);
            PopScope();
        }

        /// <summary>
        /// for (T x in list or set), for (K key in map) or for (pair&lt;K, V&gt; p in map): the loop variable has the item
        /// (key, pair) type exactly. pair&lt;K k, V v&gt; p and (K k, V v) also give the pair's parts read-only names.
        /// </summary>
        void CheckForIn(ForStatement s)
        {
            var item = (VariableDeclaration)s.initializer;
            TinyType itemType = ResolveType(item.typeName);
            Expression c = s.collection;
            TinyType t = CheckExpression(c);
            if (t.IsUntyped && !itemType.IsError)
                t = ConvertTo(c, c is CollectionExpression { keys: not null } && itemType.kind == TypeKind.Pair
                    ? _schema.MapOf(itemType.KeyType, itemType.ElementType) : _schema.ListOf(itemType));
            if (!t.IsError && RequireValue(c) && RequireTyped(c))
            {
                if (!t.IsCollection)
                    Error(c.span, $"'for … in' goes over a list, a set or a map, not {Article(t)}");
                else if (t.kind != TypeKind.Map)
                    LoopVariableType(item, itemType, t.ElementType, t);
                else if (!itemType.IsError && itemType != t.KeyType && itemType.kind != TypeKind.Pair)
                    Error(item.typeName.span, $"{Article(t)} gives its keys or its pairs: for ({t.KeyType.name} key in …) or for (pair<{t.KeyType.name}, {t.ElementType.name}> p in …)");
                else
                    LoopVariableType(item, itemType, itemType.kind == TypeKind.Pair ? _schema.PairOf(t.KeyType, t.ElementType) : t.KeyType, t);
            }
            bool hidden = s.keyName != null && s.valueName != null && item.name.text.StartsWith("(");
            item.symbol = Declare(item.name, itemType, VariableKind.Local, false, !hidden);
            if (s.keyName == null && s.valueName == null) return;
            item.symbol.IsRead = true; // read through its parts' names
            if (s.keyName != null) s.keySymbol = DeclarePart(s.keyName, itemType.IsError ? TinyType.error : itemType.KeyType);
            if (s.valueName != null) s.valueSymbol = DeclarePart(s.valueName, itemType.IsError ? TinyType.error : itemType.ElementType);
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
                Error(d.typeName.span, $"{Article(collection)} gives {given.name} values here, so declare '{d.name.text}' as {given.name}");
        }

        /// <summary>'break' and 'continue' act on the innermost loop, which must be in the same fork block (a fork block is its own flow).</summary>
        void CheckLoopJump(Statement s, string keyword)
        {
            if (_loops > 0) return;
            if (_loopsOutsideForks.Exists(n => n > 0))
                Error(s.span, $"'{keyword}' can't leave a fork block: it only acts on a loop inside the same fork block. Use 'stop fork' to end the fork block");
            else
                Error(s.span, $"'{keyword}' can only be inside a loop (while, loop or for)");
        }

        void CheckStop(StopStatement s)
        {
            if (s.isFork && _forks.Count == 0)
                Error(s.span, "'stop fork' stops the fork block it is in, so it can only be inside a fork block");
            foreach (Expression t in s.tasks)
            {
                CheckExpression(t);
                // A task, or a List<task>: "stop a, list".
                Convert(t, t.type is { kind: TypeKind.List } list && list.ElementType == TinyType.task ? list : TinyType.task);
            }
        }

        void CheckFork(ForkExpression fork)
        {
            fork.type = fork.convertedType = TinyType.task;
            bool reported = false;
            if (!IsCoroutine && _suppressCoroutineErrors == 0)
            {
                Error(new TextSpan(fork.span.Start, 4, fork.span.Line, fork.span.Column), OnlyOverTime("'fork' is"));
                reported = true;
            }
            if (reported) _suppressCoroutineErrors++;
            _forks.Add(fork);
            _loopsOutsideForks.Add(_loops);
            _loops = 0;
            try
            {
                if (fork.body != null) CheckBlock(fork.body);
                // "fork wait …": the task's progress is the wait's.
                if (fork.wait != null && IsCoroutine) fork.usesProgress = true;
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
                string name = e is CallExpression call ? call.name.text : "This";
                Error(e.span, $"'{name}' gives several values {t.name}: take them with (a, b) = {name}(…)");
                t = TinyType.error;
            }
            e.type = t;
            e.convertedType = t;
            return t;
        }

        TinyType CheckExpressionCore(Expression e)
        {
            switch (e)
            {
                case LiteralExpression lit:
                    switch (lit.kind)
                    {
                        case LiteralKind.Int: return TinyType.@int;
                        case LiteralKind.Float: return TinyType.@float;
                        case LiteralKind.Bool: return TinyType.@bool;
                        default: return TinyType.@string;
                    }

                case NameExpression name:
                {
                    VariableSymbol v = FindVariable(name.name.text);
                    if (v != null)
                    {
                        if (v == _progress) UseProgress(name.span);
                        v.IsRead = true;
                        name.variable = v;
                        return v.type;
                    }
                    GlobalSymbol g = _schema.FindGlobal(name.name.text);
                    if (g != null)
                    {
                        name.global = g;
                        return g.type;
                    }
                    ReportUnknownName(name.name);
                    return TinyType.error;
                }

                case CallExpression call:
                    CheckCall(call, false);
                    return call.type;

                case TupleItemExpression item:
                    return item.type ?? TinyType.error;

                case MemberExpression { isShorthand: true }:
                    return TinyType.untypedEnum;

                case MemberExpression m:
                    m.property = CheckProperty(m.@object, m.name);
                    if (m.property != null && m.@object.type.IsState) UseState(m.@object, StateAccess.Get);
                    return m.property?.type ?? TinyType.error;

                case UnaryExpression u:
                    CheckExpression(u.operand);
                    return CheckUnaryOperator(u);

                case BinaryExpression b:
                    CheckExpression(b.left);
                    CheckExpression(b.right);
                    CheckBinaryOperator(b, LanguageSchema.OperatorText(b.@operator));
                    return b.type;

                case ConditionalExpression c:
                    return CheckConditional(c);

                case VectorExpression v:
                {
                    bool ok = true;
                    foreach (Expression el in v.elements)
                    {
                        CheckExpression(el);
                        if (el.type.IsError || !RequireValue(el)) ok = false;
                    }
                    return ok ? TinyType.untypedVector : TinyType.error;
                }

                case PairExpression p:
                {
                    CheckExpression(p.key);
                    CheckExpression(p.value);
                    bool ok = !p.key.type.IsError && RequireValue(p.key) && !p.value.type.IsError && RequireValue(p.value);
                    return ok ? TinyType.untypedPair : TinyType.error;
                }

                case CollectionExpression col:
                {
                    bool ok = true;
                    foreach (Expression el in col.elements)
                    {
                        CheckExpression(el);
                        if (el.type.IsError || !RequireValue(el)) ok = false;
                    }
                    if (col.keys != null)
                        foreach (Expression k in col.keys)
                        {
                            CheckExpression(k);
                            if (k.type.IsError || !RequireValue(k)) ok = false;
                        }
                    return ok ? TinyType.untypedCollection : TinyType.error;
                }

                case IndexExpression ix:
                    return CheckIndex(ix.@object, ix.index);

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
                return (na.variable != null && na.variable == nb.variable) || (na.global != null && na.global == nb.global);
            return a is MemberExpression ma && b is MemberExpression mb && ma.property != null && ma.property == mb.property && SameCollection(ma.@object, mb.@object);
        }

        /// <summary>list[i] (an int) or map[key]: the item's type.</summary>
        TinyType CheckIndex(Expression obj, Expression index)
        {
            TinyType t = CheckExpression(obj);
            CheckExpression(index);
            if (t.IsError || !RequireValue(obj) || !RequireTyped(obj)) return TinyType.error;
            if (t.kind != TypeKind.List && t.kind != TypeKind.Map)
            {
                Error(obj.span, t.kind == TypeKind.Set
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
            bool isStatic = call.isMethod && TryBindTypeName(call.arguments[0], out typeName);
            for (int i = isStatic ? 1 : 0; i < call.arguments.Count; i++) CheckExpression(call.arguments[i]);
            call.type = call.convertedType = TinyType.error;

            string name = call.name.text;
            if (call.isWait && call.name.span.Length == 0) // wait t
            {
                TinyType t = call.arguments[0].type;
                if (!t.IsError && t.kind != TypeKind.Task)
                {
                    Error(call.arguments[0].span, $"'wait' takes a task, seconds, until, all, any or a call that waits, not {Article(t)}");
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
                    Error(call.name.span, typeName.FindStaticProperty(name) != null
                        ? $"'{typeName.name}.{name}' is a value, not a function: write it without ( )"
                        : $"{typeName.name} has no function '{name}'");
                    return;
                }
            }
            else if (call.isMethod)
            {
                Expression obj = call.arguments[0];
                if (obj.type.IsError || !RequireValue(obj) || !RequireTyped(obj)) return;
                candidates = obj.type.FindMethods(name);
                what = $"'{obj.type.name}.{name}'";
                if (candidates.Count == 0)
                {
                    if (obj.type.FindStaticMethods(name).Count > 0)
                        Error(call.name.span, $"'{name}' belongs to the type: write {obj.type.name}.{name}()");
                    else Error(call.name.span, obj.type.FindProperty(name) != null
                        ? $"'{name}' is a property of {obj.type.name}, not a method: write it without ( )"
                        : $"{obj.type.name} has no method '{name}'");
                    return;
                }
            }
            else candidates = _schema.FindFunctions(name);
            if (candidates.Count == 0)
            {
                if (FindVariable(name) != null || _schema.FindGlobal(name) != null)
                    Error(call.name.span, $"'{name}' is a variable, not a function");
                else if (!call.isMethod && name == "pair")
                    Error(call.name.span, "A pair is written key: value, for example \"a\": 1, not pair(key, value)");
                else if (!call.isMethod && _schema.FindType(name)?.Constructors.Count > 0)
                    CheckConstructorCall(call);
                else if (_schema.FindType(name) != null)
                    Error(call.name.span, $"'{name}' is a type, not a function");
                else
                    Error(call.name.span, name == "Seconds" ? "Unknown function 'Seconds': wait a time with wait seconds 2" : $"Unknown function '{name}'");
                return;
            }

            FunctionSymbol fn = ResolveOverload(candidates, call.arguments, call.name, what, call.isMethod ? 1 : 0);
            if (fn == null)
            {
                TinyType common = candidates[0].returnType;
                foreach (FunctionSymbol c in candidates)
                    if (c.returnType != common) common = TinyType.error;
                call.type = call.convertedType = common == TinyType.@void ? TinyType.error : common;
                return;
            }

            call.function = fn;
            call.type = call.convertedType = fn.returnType;
            if (call.isMethod && fn.returnType == TinyType.@void) CheckLinkUnchanged(RootVariable(call.arguments[0]), call.name.span);
            if (call.isMethod && fn.isIntrinsic && fn.returnType == TinyType.@void)
            {
                CheckNotIterated(call.arguments[0], call.name.span);
                CheckNotRef(call.arguments[0], call.name.span);
            }
            for (int i = 0; i < call.arguments.Count; i++)
                ApplyConversion(call.arguments[i], fn.ParameterTypeAt(i));

            TextSpan waitSpan = call.isWait ? new TextSpan(call.span.Start, 4, call.span.Line, call.span.Column) : call.name.span;
            if (fn.kind != FunctionKind.Normal && !IsCoroutine)
            {
                if (_suppressCoroutineErrors == 0)
                    Error(waitSpan, OnlyOverTime(call.isWait ? "'wait' is" : $"'{name}' waits, so it is"));
                return;
            }
            if (call.isWait != (fn.kind != FunctionKind.Normal))
            {
                Error(call.name.span, call.isWait
                    ? $"'{name}' doesn't wait: 'wait' takes a task, seconds, until, all, any or a call that waits, for example: wait seconds 2"
                    : Parser.IsWaitForm(name) ? $"'{name}' waits: write wait {name} …" : $"'{name}' waits: write wait {name}(…)");
                return;
            }
            if (fn.kind == FunctionKind.Normal) return;
            if (_waitHost == null)
            {
                Error(waitSpan, $"Misplaced 'wait': {_noWaitReason}");
            }
            else if (_waitHost.waitCall != null)
            {
                Error(waitSpan, $"Only one wait per statement: 'wait {_waitHost.waitCall.name.text}' is already in it");
            }
            else
            {
                _waitHost.waitCall = call;
            }
        }

        /// <summary>
        /// Vector2(1, 2): the constructor that fits the arguments best, as for a function. pair(k, v) takes its
        /// types from its arguments, so they must have their own types.
        /// </summary>
        void CheckConstructorCall(CallExpression call)
        {
            TinyType type = _schema.FindType(call.name.text);
            var candidates = new List<FunctionSymbol>();
            foreach (ConstructorSymbol c in type.Constructors)
                candidates.Add(new FunctionSymbol(type.name, type, c.parameters, FunctionKind.Normal, false, false));
            FunctionSymbol fn = ResolveOverload(candidates, call.arguments, call.name, $"'{type.name}'", 0);
            if (fn == null) return;
            call.constructor = type.Constructors[candidates.IndexOf(fn)];
            call.type = call.convertedType = type;
            for (int i = 0; i < call.arguments.Count; i++) ApplyConversion(call.arguments[i], fn.parameters[i]);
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
                if (a.type.IsError) valid = false;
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
                Error(at.span, $"The call to {what} is ambiguous between {best} and {tie}");
                return null;
            }

            if (!anyArity && candidates.Count == 1)
            {
                FunctionSymbol only = candidates[0];
                int expected = only.parameters.Length - skip, given = args.Count - skip;
                string count = only.isVariadic ? $"at least {expected}" : expected.ToString();
                Error(at.span, $"{what} takes {count} argument{(expected == 1 && !only.isVariadic ? "" : "s")}, but {given} {(given == 1 ? "was" : "were")} given");
                return null;
            }

            var sb = new StringBuilder();
            sb.Append("No version of ").Append(what).Append(" takes (");
            for (int i = skip; i < args.Count; i++)
            {
                if (i > skip) sb.Append(", ");
                sb.Append(args[i].type.name);
            }
            sb.Append("). Available: ");
            for (int i = 0; i < candidates.Count && i < 6; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(candidates[i]);
            }
            if (candidates.Count > 6) sb.Append(", …");
            Error(at.span, sb.ToString());
            return null;
        }

        TinyType CheckUnaryOperator(UnaryExpression u)
        {
            TinyType t = u.operand.type;
            if (t.IsError || !RequireValue(u.operand)) return TinyType.error;
            string op = LanguageSchema.OperatorText(u.@operator);

            if (u.@operator == UnaryOperator.Not)
            {
                if (ConversionCost(u.operand, TinyType.@bool) >= 0)
                {
                    ApplyConversion(u.operand, TinyType.@bool);
                    return TinyType.@bool;
                }
                Error(u.operatorSpan, $"'!' needs a bool, not {Article(t)}");
                return TinyType.error;
            }

            if (u.@operator == UnaryOperator.Cast) return CheckCast(u);
            if (t.IsNumeric) return t;
            if (t.ValueType.IsNumeric)
            {
                ApplyConversion(u.operand, t.ValueType);
                return t.ValueType;
            }
            IReadOnlyList<FunctionSymbol> ops = _schema.FindOperators(u.@operator);
            if (ops.Count > 0)
            {
                FunctionSymbol fn = PickSilently(ops, [u.operand]);
                if (fn != null)
                {
                    u.operatorFunction = fn;
                    ApplyConversion(u.operand, fn.parameters[0]);
                    return fn.returnType;
                }
            }
            if (t.IsUntyped) { RequireTyped(u.operand); return TinyType.error; }
            Error(u.operatorSpan, $"Operator '{op}' can't be applied to {Article(t)}");
            return TinyType.error;
        }

        /// <summary>(T) x: an implicit conversion, int ↔ float, or a cast registered with AddCast.</summary>
        TinyType CheckCast(UnaryExpression u)
        {
            TinyType target = _schema.FindType(u.castTypeName.text);
            TinyType t = u.operand.type;
            if (ConversionCost(u.operand, target) >= 0)
            {
                ApplyConversion(u.operand, target);
                return target;
            }
            if (t.IsNumeric && target.IsNumeric) return target;
            FunctionSymbol cast = t.FindCast(target, false);
            if (cast != null)
            {
                u.operatorFunction = cast;
                return target;
            }
            if (t.IsUntyped) { RequireTyped(u.operand); return TinyType.error; }
            Error(u.operatorSpan, $"Can't cast {Article(t)} to {target.name}");
            return TinyType.error;
        }

        /// <summary>Sets b.Type (and the conversions of both sides). Both sides must be checked already.</summary>
        void CheckBinaryOperator(BinaryExpression b, string opText)
        {
            b.type = b.convertedType = TinyType.error;
            Expression l = b.left, r = b.right;
            if (l.type.IsError || r.type.IsError) return;
            bool lv = RequireValue(l), rv = RequireValue(r);
            if (!lv || !rv) return;
            TinyType lt = l.type, rt = r.type;
            TinyType result = TinyType.error;

            switch (b.@operator)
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
                        Error(b.operatorSpan, $"'{opText}' needs bool values on both sides, not {lt.name} and {rt.name}");
                        return;
                    }
                    break;

                case BinaryOperator.Add when lt.ValueType == TinyType.@string || rt.ValueType == TinyType.@string:
                    if (!RequireTyped(l) || !RequireTyped(r)) return;
                    ApplyConversion(l, lt.ValueType);
                    ApplyConversion(r, rt.ValueType);
                    b.isStringConcat = true;
                    result = TinyType.@string;
                    break;

                default:
                    if (lt.IsUntyped && rt.IsUntyped)
                    {
                        RequireTyped(l);
                        return;
                    }
                    // A registered operator wins over the built-in rule (e.g. a language's own == for its vectors).
                    IReadOnlyList<FunctionSymbol> ops = _schema.FindOperators(b.@operator);
                    FunctionSymbol fn = ops.Count > 0 ? PickSilently(ops, [l, r]) : null;
                    if (fn != null)
                    {
                        b.operatorFunction = fn;
                        ApplyConversion(l, fn.parameters[0]);
                        ApplyConversion(r, fn.parameters[1]);
                        result = fn.returnType;
                    }
                    // Two states compare (and add) their values, not which states they are.
                    else result = (lt.IsState || rt.IsState ? null : ResolveBuiltInBinary(b, lt, rt)) ?? ResolveBuiltInBinary(b, lt.ValueType, rt.ValueType);
                    if (result == null)
                    {
                        if (lt.IsUntyped) { RequireTyped(l); return; }
                        if (rt.IsUntyped) { RequireTyped(r); return; }
                        Error(b.operatorSpan, $"Operator '{opText}' can't be applied to {lt.name} and {rt.name}");
                        return;
                    }
                    break;
            }
            b.type = b.convertedType = result;
        }

        /// <summary>The built-in numeric, comparison and equality rules. Null when they don't apply.</summary>
        TinyType ResolveBuiltInBinary(BinaryExpression b, TinyType lt, TinyType rt)
        {
            Expression l = b.left, r = b.right;
            bool numeric = lt.IsNumeric && rt.IsNumeric;
            TinyType common = lt == TinyType.@int && rt == TinyType.@int ? TinyType.@int : TinyType.@float;
            switch (b.@operator)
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
                    // lt / rt may be the values of shared states (weather == .Rain): both sides convert.
                    if (!lt.IsUntyped && ConversionCost(r, lt) >= 0)
                    {
                        ApplyConversion(l, lt);
                        ApplyConversion(r, lt);
                        return TinyType.@bool;
                    }
                    if (!rt.IsUntyped && ConversionCost(l, rt) >= 0)
                    {
                        ApplyConversion(l, rt);
                        ApplyConversion(r, rt);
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
            CheckCondition(c.condition, "?:");
            TinyType a = CheckExpression(c.whenTrue);
            TinyType b = CheckExpression(c.whenFalse);
            if (a.IsError || b.IsError) return TinyType.error;
            bool av = RequireValue(c.whenTrue), bv = RequireValue(c.whenFalse);
            if (!av || !bv) return TinyType.error;

            if (a.IsUntyped && a == b) return a;
            if (a == b) return a;
            if (a.IsNumeric && b.IsNumeric)
            {
                ApplyConversion(c.whenTrue, TinyType.@float);
                ApplyConversion(c.whenFalse, TinyType.@float);
                return TinyType.@float;
            }
            if (!a.IsUntyped && ConversionCost(c.whenFalse, a) >= 0 && (b.IsUntyped || ConversionCost(c.whenTrue, b) < 0))
            {
                ApplyConversion(c.whenFalse, a);
                return a;
            }
            if (!b.IsUntyped && ConversionCost(c.whenTrue, b) >= 0)
            {
                ApplyConversion(c.whenTrue, b);
                return b;
            }
            Error(c.span, $"The two results of '?:' have different types: {a.name} and {b.name}");
            return TinyType.error;
        }

        // ---- Conversions --------------------------------------------------------------------

        bool RequireValue(Expression e)
        {
            if (e.type != TinyType.@void) return true;
            string name = e is CallExpression call ? $"'{call.name.text}'" : "This";
            Error(e.span, $"{name} doesn't return a value");
            e.type = e.convertedType = TinyType.error;
            return false;
        }

        bool RequireTyped(Expression e)
        {
            if (!e.type.IsUntyped) return true;
            if (e is PairExpression p && RequireTyped(p.key) && RequireTyped(p.value))
            {
                ApplyConversion(e, _schema.PairOf(p.key.type, p.value.type));
                return true;
            }
            if (e.type.IsError) return false;
            if (e is MemberExpression { isShorthand: true } m)
                Error(e.span, $"The enum type of '.{m.name.text}' is unknown here: write its type too, for example MyEnum.{m.name.text}");
            else Error(e.span, e.type == TinyType.untypedVector
                ? "The type of this vector literal is unknown here. Store it in a typed variable first, for example Vector2 v = (1, 2)"
                : "The type of this literal is unknown here. Store it in a typed variable first, for example list<int> numbers = [1, 2]");
            e.type = e.convertedType = TinyType.error;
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
            TinyType t = e.type;
            if (t == null || t.IsError || target.IsError) return 0;
            if (!t.IsUntyped) return ConversionCost(t, target);
            if (e is VectorExpression v) return BestConstructor(v, target, out _);
            if (e is CollectionExpression col) return CollectionCost(col, target);
            if (e is MemberExpression { isShorthand: true } m) return EnumValue(target, m.name.text) != null ? 0 : -1;
            if (e is PairExpression p)
            {
                if (target.kind != TypeKind.Pair) return -1;
                int k = ConversionCost(p.key, target.KeyType);
                int val = ConversionCost(p.value, target.ElementType);
                return k < 0 || val < 0 ? -1 : k + val;
            }
            if (e is ConditionalExpression c)
            {
                int a = ConversionCost(c.whenTrue, target);
                int b = ConversionCost(c.whenFalse, target);
                if (a < 0 || b < 0) return -1;
                return a > b ? a : b;
            }
            return -1;
        }

        /// <summary>The value 'name' of an enum target, the property behind Element.Fire; null if there is none.</summary>
        static PropertySymbol EnumValue(TinyType target, string name) =>
            target.kind == TypeKind.Enum ? target.FindStaticProperty(name) : null;

        /// <summary>A literal fits a collection type when each item (key, value) converts to it; [] fits any.</summary>
        static int CollectionCost(CollectionExpression c, TinyType target)
        {
            if (!target.IsCollection) return -1;
            if (c.elements.Count == 0) return 1;
            bool pairs = PairItems(c, target);
            if ((c.keys != null) != (target.kind == TypeKind.Map || pairs)) return -1;
            TinyType keyType = pairs ? target.ElementType.KeyType : target.KeyType;
            TinyType valueType = pairs ? target.ElementType.ElementType : target.ElementType;
            int total = 1;
            for (int i = 0; i < c.elements.Count; i++)
            {
                int cost = ConversionCost(c.elements[i], valueType);
                if (cost < 0) return -1;
                total += cost;
                if (c.keys == null) continue;
                cost = ConversionCost(c.keys[i], keyType);
                if (cost < 0) return -1;
                total += cost;
            }
            return total;
        }

        /// <summary>["a": 1, "b": 2] made into a list or set of pairs rather than a map.</summary>
        static bool PairItems(CollectionExpression c, TinyType target) =>
            c.keys != null && target.kind != TypeKind.Map && target.IsCollection && target.ElementType.kind == TypeKind.Pair;

        static int BestConstructor(VectorExpression v, TinyType target, out ConstructorSymbol best)
        {
            best = null;
            int bestCost = -1;
            foreach (ConstructorSymbol ctor in target.Constructors)
            {
                if (ctor.parameters.Length != v.elements.Count) continue;
                int total = 1;
                for (int i = 0; i < ctor.parameters.Length && total >= 0; i++)
                {
                    int c = ConversionCost(v.elements[i], ctor.parameters[i]);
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
            if (e.type == null || e.type.IsError || target.IsError) return;
            // A state read as its value (or as any value: Log, wait until change) needs get; passed on as it is, both.
            if (e.type.IsState) UseState(e, target == e.type ? StateAccess.GetSet : StateAccess.Get);
            if (e.type.IsUntyped)
            {
                if (e is VectorExpression v)
                {
                    BestConstructor(v, target, out ConstructorSymbol ctor);
                    if (ctor == null) return;
                    v.constructor = ctor;
                    for (int i = 0; i < v.elements.Count; i++) ApplyConversion(v.elements[i], ctor.parameters[i]);
                }
                else if (e is CollectionExpression col)
                {
                    if (!target.IsCollection) return;
                    bool pairs = PairItems(col, target);
                    foreach (Expression el in col.elements) ApplyConversion(el, pairs ? target.ElementType.ElementType : target.ElementType);
                    if (col.keys != null)
                        foreach (Expression k in col.keys) ApplyConversion(k, pairs ? target.ElementType.KeyType : target.KeyType);
                }
                else if (e is MemberExpression { isShorthand: true } m)
                {
                    m.property = EnumValue(target, m.name.text);
                    if (m.property == null) return;
                    NameExpression n = (NameExpression)m.@object;
                    n.typeName = n.type = n.convertedType = target;
                }
                else if (e is PairExpression p)
                {
                    if (target.kind != TypeKind.Pair) return;
                    ApplyConversion(p.key, target.KeyType);
                    ApplyConversion(p.value, target.ElementType);
                }
                else if (e is ConditionalExpression c)
                {
                    ApplyConversion(c.whenTrue, target);
                    ApplyConversion(c.whenFalse, target);
                }
                e.type = target;
            }
            e.convertedType = target;
        }

        /// <summary>Converts e to target (reporting why it can't) and returns its type, target or the error type.</summary>
        TinyType ConvertTo(Expression e, TinyType target)
        {
            Convert(e, target);
            return e.type == target ? target : TinyType.error;
        }

        /// <summary>Converts e to target, or reports why it can't.</summary>
        void Convert(Expression e, TinyType target)
        {
            if (e.type.IsError || target.IsError) return;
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
            if (e is MemberExpression { isShorthand: true } shorthand)
            {
                Error(e.span, target.kind == TypeKind.Enum
                    ? $"{target.name} has no value '{shorthand.name.text}'"
                    : $"'.{shorthand.name.text}' is an enum value, but here it would be {Article(target)}");
                e.type = e.convertedType = TinyType.error;
                return;
            }
            if (e is PairExpression pair)
            {
                if (target.kind != TypeKind.Pair)
                    Error(e.span, $"A pair literal (key: value) can't be {Article(target)}");
                else
                {
                    Convert(pair.key, target.KeyType);
                    Convert(pair.value, target.ElementType);
                }
                e.type = e.convertedType = TinyType.error;
                return;
            }
            if (e.type == TinyType.untypedVector)
            {
                if (target.kind == TypeKind.Pair)
                    Error(e.span, "A pair is written key: value, for example \"a\": 1, not (key, value)");
                else if (e is VectorExpression v && target.Constructors.Count > 0)
                    Error(e.span, $"Can't make {Article(target)} from this vector literal of {v.elements.Count} values");
                else
                    Error(e.span, $"A vector literal can't be {Article(target)}");
                return;
            }
            if (e.type == TinyType.@float && target == TinyType.@int)
                Error(e.span, "Cannot convert float to int: there is no automatic rounding (use (int) or Round)");
            else
                Error(e.span, $"Cannot convert {e.type.name} to {target.name}");
        }

        /// <summary>A collection literal that doesn't fit: says which item doesn't.</summary>
        void ConvertCollection(CollectionExpression c, TinyType target)
        {
            if (!target.IsCollection)
                Error(c.span, $"A [ ] literal can't be {Article(target)}");
            else if (c.keys != null && target.kind != TypeKind.Map && target.ElementType.kind != TypeKind.Pair)
                Error(c.span, $"'key: value' items make a map or a collection of pairs, not {Article(target)}");
            else if (c.keys == null && target.kind == TypeKind.Map)
                Error(c.span, "A map literal has 'key: value' items, for example [\"a\": 1, \"b\": 2]");
            else
            {
                bool pairs = PairItems(c, target);
                for (int i = 0; i < c.elements.Count; i++)
                {
                    Convert(c.elements[i], pairs ? target.ElementType.ElementType : target.ElementType);
                    if (c.keys != null) Convert(c.keys[i], pairs ? target.ElementType.KeyType : target.KeyType);
                }
            }
            c.type = c.convertedType = TinyType.error;
        }

        static string Article(TinyType t)
        {
            string n = t.name;
            if (n.Length == 0) return n;
            char c = char.ToLowerInvariant(n[0]);
            bool vowel = c is 'a' or 'e' or 'i' or 'o' or 'u';
            return (vowel ? "an " : "a ") + n;
        }
    }
}
