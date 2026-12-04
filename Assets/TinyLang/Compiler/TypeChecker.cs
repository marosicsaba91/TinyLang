using System.Collections.Generic;
using System.Text;

namespace Tiny.Compiler
{
    public enum ScriptKind
    {
        /// <summary>TinyMethod: runs to completion in one call. Waits and fork are compile errors.</summary>
        Method,
        /// <summary>TinyCoroutine: runs over frames. Waits and fork are allowed.</summary>
        Coroutine,
    }

    public sealed class CompileOptions
    {
        public ScriptKind Kind = ScriptKind.Method;
        /// <summary>When set, the [In] rows must have exactly these types, by position.</summary>
        public IReadOnlyList<TinyType> ExpectedInputs;
        /// <summary>When set, the [Out] rows must have exactly these types, by position.</summary>
        public IReadOnlyList<TinyType> ExpectedOutputs;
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
            public readonly Dictionary<string, VariableSymbol> Variables = new Dictionary<string, VariableSymbol>();
            public readonly List<VariableSymbol> InOrder = new List<VariableSymbol>();

            public Scope(Scope parent)
            {
                Parent = parent;
                Depth = parent == null ? 0 : parent.Depth + 1;
            }
        }

        readonly LanguageSchema _schema;
        readonly CompileOptions _options;
        readonly DiagnosticBag _diagnostics;
        readonly HashSet<string> _allDeclaredNames = new HashSet<string>();
        readonly HashSet<string> _endedScopeNames = new HashSet<string>();
        // Names used where they were not visible: no "never used" warning on top of that error.
        readonly HashSet<string> _unresolvedNames = new HashSet<string>();
        Scope _scope;
        int _suppressCoroutineErrors;

        // ---- Waits as values, and 'progress' ----
        // A wait (or blocking coroutine call) gives its overall progress, 0..1, and may be part of the
        // statement it is in: "progress = (WaitSeconds(1) + i) / 7". That statement runs again on every
        // frame of the wait, so it may hold one wait only, and nothing else with a side effect.

        /// <summary>The statement whose value may hold a wait, or null where no wait may be.</summary>
        Statement _waitHost;
        /// <summary>Why no wait may be here (when <see cref="_waitHost"/> is null).</summary>
        string _noWaitReason;
        /// <summary>The forks being checked, innermost last: a use of 'progress' belongs to the innermost.</summary>
        readonly List<ForkExpression> _forks = new List<ForkExpression>();
        VariableSymbol _progress;
        Script _script;

        /// <summary>The built-in float each flow (the main code and every fork) reports its progress in.</summary>
        public const string ProgressName = "progress";

        public readonly List<VariableSymbol> Inputs = new List<VariableSymbol>();
        public readonly List<VariableSymbol> Outputs = new List<VariableSymbol>();
        public readonly List<VariableSymbol> Refs = new List<VariableSymbol>();
        public readonly List<VariableSymbol> Variables = new List<VariableSymbol>();

        public TypeChecker(LanguageSchema schema, CompileOptions options, DiagnosticBag diagnostics)
        {
            _schema = schema;
            _options = options ?? new CompileOptions();
            _diagnostics = diagnostics;
        }

        bool IsCoroutine => _options.Kind == ScriptKind.Coroutine;

        void Error(TextSpan span, string message) => _diagnostics.Error(span, message);

        // ---- Script -------------------------------------------------------------------------

        public void Check(Script script)
        {
            foreach (HeaderRow row in script.Header)
                if (row.Name != null) _allDeclaredNames.Add(row.Name.Text);
            CollectDeclaredNames(script.Statements);

            _script = script;
            _progress = new VariableSymbol(ProgressName, TinyType.Float, VariableKind.Progress, new TextSpan(0, 0, 1, 1), false, 0);
            script.Progress = _progress;

            // A row is declared at its own line, like a local: a line above it can't use it yet.
            _scope = new Scope(null);
            foreach (Statement s in script.Statements) CheckStatement(s);
            CheckSignature(script);
            PopScope();
            CheckForkJoins(script.Statements);
            CheckOutputsAssigned(script.Statements);
        }

        // ---- [Out] rows get a value on every path ------------------------------------------------

        /// <summary>
        /// An [Out] row without a value ("[Out] int n") must be assigned ("n = ...", or "n += ...") on
        /// every path after its line: the method's result is always something the code meant to give.
        /// </summary>
        void CheckOutputsAssigned(List<Statement> statements)
        {
            for (int i = 0; i < statements.Count; i++)
            {
                if (!(statements[i] is RowStatement r)) continue;
                HeaderRow row = r.Row;
                if (!row.IsOutput || row.Default != null || row.Computed != null || row.Symbol == null || row.Symbol.Type.IsError) continue;
                if (!AssignsAll(statements, i + 1, row.Symbol))
                    Error(row.Name.Span, $"The [Out] row '{row.Name.Text}' must get a value on every path: give the row one ('= ...') or assign it below");
            }
        }

        /// <summary>
        /// Whether running <paramref name="statements"/> from <paramref name="from"/> always assigns
        /// <paramref name="v"/> ("=", or a compound "+=" / "++" ..., which works on the value it keeps).
        /// </summary>
        static bool AssignsAll(List<Statement> statements, int from, VariableSymbol v)
        {
            for (int i = from; i < statements.Count; i++)
            {
                switch (statements[i])
                {
                    case Assignment a when a.Symbol == v:
                        return true;
                    case IfStatement f when f.Else != null:
                        bool all = AssignsAll(f.Else.Statements, 0, v);
                        foreach (IfBranch b in f.Branches)
                            all &= b.Body != null && AssignsAll(b.Body.Statements, 0, v);
                        if (all) return true;
                        break;
                }
            }
            return false;
        }

        // ---- One instance per fork ---------------------------------------------------------------

        /// <summary>
        /// Every fork has at most one running instance (one pointer per fork block), so a fork inside a loop
        /// must have ended before the next iteration: later in the loop body (in the fork's block or an
        /// enclosing one) a WaitAll / WaitUntil / Stop must name its task variable. Returns the forks of
        /// <paramref name="statements"/> that are not joined yet (each with its task variable or null).
        /// </summary>
        List<(ForkExpression fork, VariableSymbol task)> CheckForkJoins(List<Statement> statements)
        {
            var pending = new List<(ForkExpression fork, VariableSymbol task)>();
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
                        pending.RemoveAll(p => p.task != null && Joins(call, p.task));
                        break;
                    case Statement w when w.WaitCall != null: // "progress = WaitAll(t)"
                        pending.RemoveAll(p => p.task != null && Joins(w.WaitCall, p.task));
                        break;
                    case IfStatement i:
                        foreach (IfBranch b in i.Branches)
                            if (b.Body != null) pending.AddRange(CheckForkJoins(b.Body.Statements));
                        if (i.Else != null) pending.AddRange(CheckForkJoins(i.Else.Statements));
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

            void LoopBody(Block body)
            {
                foreach ((ForkExpression fork, VariableSymbol task) in CheckForkJoins(body.Statements))
                {
                    var at = new TextSpan(fork.Span.Start, 4, fork.Span.Line, fork.Span.Column);
                    if (task == null)
                        Error(at, "A fork inside a loop needs a task variable, so the loop body can wait for it (WaitAll) or Stop it before the next iteration: a fork runs only once at a time");
                    else
                        Error(at, $"A fork inside a loop must end before the next iteration: wait for '{task.Name}' (WaitAll or WaitUntil) or Stop it later in the loop body");
                }
            }
        }

        void AddFork(List<(ForkExpression fork, VariableSymbol task)> pending, ForkExpression fork, VariableSymbol task)
        {
            // The fork block is its own flow: its loops are checked on their own, and nothing leaks out.
            if (fork.Body != null) CheckForkJoins(fork.Body.Statements);
            pending.Add((fork, task));
        }

        /// <summary>WaitAll(.., t, ..), Stop(.., t, ..), or WaitUntil(t) / WaitUntil(t &amp; ...): the task has ended after this call.</summary>
        static bool Joins(CallExpression call, VariableSymbol task)
        {
            FunctionSymbol fn = call.Function;
            if (fn == null || !fn.IsIntrinsic) return false;
            switch (fn.Name)
            {
                case "WaitAll":
                case "Stop":
                    foreach (Expression arg in call.Arguments)
                        if (arg is NameExpression n && n.Variable == task) return true;
                    return false;
                case "WaitUntil":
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
                    if (f.Body != null) CollectDeclaredNames(f.Body.Statements);
                    break;
            }
        }

        void CheckHeaderRow(HeaderRow row)
        {
            TinyType type = ResolveType(row.TypeName);
            string side = row.IsOutput ? "[Out]" : "[In]";
            bool isRef = false;
            Expression value = row.Default;
            if (value is RefExpression)
            {
                isRef = true;
                value.Type = value.ConvertedType = type;
                if (row.IsOutput)
                    Error(value.Span, "@Ref is only allowed in [In] rows");
                else if (!type.IsError && type.Kind != TypeKind.Reference)
                    Error(value.Span, $"@Ref needs a reference type, but '{type.Name}' is not one");
            }
            else if (value != null)
            {
                if (!IsLiteral(value))
                {
                    Error(value.Span, $"An {side} default must be a literal, such as 3, true, \"text\", (1, 2) or @Ref");
                    CheckExpression(value);
                }
                else
                {
                    CheckExpression(value);
                    Convert(value, type);
                }
            }

            VariableSymbol v = Declare(row.Name, type, row.IsOutput ? VariableKind.Output : VariableKind.Input, isRef);
            row.Symbol = v;
            List<VariableSymbol> rows = row.IsOutput ? Outputs : Inputs;
            row.Index = rows.Count;
            rows.Add(v);
        }

        internal static bool IsLiteral(Expression e)
        {
            if (e is LiteralExpression) return true;
            if (e is VectorExpression v)
            {
                foreach (Expression el in v.Elements)
                    if (!(el is LiteralExpression lit) || (lit.Kind != LiteralKind.Int && lit.Kind != LiteralKind.Float))
                        return false;
                return true;
            }
            return false;
        }

        void CheckSignature(Script script)
        {
            CheckSignatureSide(script, false, _options.ExpectedInputs, Inputs);
            CheckSignatureSide(script, true, _options.ExpectedOutputs, Outputs);
        }

        void CheckSignatureSide(Script script, bool output, IReadOnlyList<TinyType> expected, List<VariableSymbol> actual)
        {
            if (expected == null) return;
            string side = output ? "[Out]" : "[In]";
            var rows = new List<HeaderRow>();
            foreach (HeaderRow r in script.Header)
                if (r.IsOutput == output) rows.Add(r);

            if (rows.Count != expected.Count)
            {
                TextSpan span = rows.Count > 0 ? rows[rows.Count - 1].Span : new TextSpan(0, 0, 1, 1);
                Error(span, $"The C# signature has {expected.Count} {side} row{(expected.Count == 1 ? "" : "s")}, but the code has {rows.Count}");
            }
            int n = rows.Count < expected.Count ? rows.Count : expected.Count;
            for (int i = 0; i < n; i++)
            {
                TinyType want = expected[i];
                TinyType got = rows[i].Symbol != null ? rows[i].Symbol.Type : TinyType.Error;
                if (got.IsError || want == null || got == want) continue;
                Error(rows[i].TypeName.Span, $"The {Ordinal(i + 1)} {side} row must be '{want.Name}' to match the method signature");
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

        void PushScope() => _scope = new Scope(_scope);

        void PopScope()
        {
            foreach (VariableSymbol v in _scope.InOrder)
            {
                if (_scope.Parent != null) _endedScopeNames.Add(v.Name);
                if (_options.WarnUnusedVariables && v.Kind == VariableKind.Local && !v.IsRead && !v.Type.IsError && !_unresolvedNames.Contains(v.Name))
                    _diagnostics.Warning(v.DeclarationSpan, $"'{v.Name}' is never used");
            }
            _scope = _scope.Parent;
        }

        VariableSymbol FindVariable(string name)
        {
            for (Scope s = _scope; s != null; s = s.Parent)
                if (s.Variables.TryGetValue(name, out VariableSymbol v)) return v;
            return name == ProgressName ? _progress : null;
        }

        /// <summary>A use of 'progress': it belongs to the innermost fork, or to the main code.</summary>
        void UseProgress(TextSpan at)
        {
            if (!IsCoroutine)
            {
                if (_suppressCoroutineErrors == 0) Error(at, "'progress' is only for a TinyCoroutine");
                return;
            }
            if (_forks.Count > 0) _forks[_forks.Count - 1].UsesProgress = true;
            else if (_script != null) _script.UsesProgress = true;
        }

        TinyType ResolveType(NameToken name)
        {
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
            return TinyType.Error;
        }

        VariableSymbol Declare(NameToken name, TinyType type, VariableKind kind, bool isRef)
        {
            var v = new VariableSymbol(name.Text, type, kind, name.Span, isRef, _scope.Depth);
            bool ok = true;
            if (Lexer.IsKeyword(name.Text))
            {
                ok = false; // already reported by the parser
            }
            else if (name.Text == ProgressName)
            {
                Error(name.Span, "'progress' is built in: the main code and every fork have their own, to report how far they are (0..1)");
                ok = false;
            }
            else if (_schema.FindType(name.Text) != null)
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
                        Error(name.Span, $"'{name.Text}' is already declared on line {existing.DeclarationSpan.Line}");
                    else
                        Error(name.Span, $"'{name.Text}' is already declared in an outer block on line {existing.DeclarationSpan.Line}; a name always means one variable");
                    ok = false;
                }
            }
            if (ok)
            {
                _scope.Variables.Add(v.Name, v);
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
            if (_schema.FindFunctions(n).Count > 0)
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
            _noWaitReason = "a wait can only be a statement of its own, or the value of '=' or of a declaration, for example: progress = WaitSeconds(2)";
            if (forHeader)
                _noWaitReason = "a wait can't be in a for header";
            else
            {
                switch (statement)
                {
                    case VariableDeclaration d when d.Compound == null && d.Initializer != null && !(d.Initializer is ForkExpression) && !(d.Initializer is RefExpression):
                    case Assignment a when a.Operator == AssignmentOperator.Assign && !(a.Value is ForkExpression):
                    case ExpressionStatement _:
                        _waitHost = statement;
                        break;
                    case Assignment _:
                    case VariableDeclaration vd when vd.Compound != null:
                        _noWaitReason = "a wait can't be in '+=', '-=' ...: the statement runs again on every frame of the wait, so write it with '=', for example: progress = (WaitSeconds(1) + i) / 7";
                        break;
                }
            }
            try
            {
                switch (statement)
                {
                    case VariableDeclaration d: CheckDeclaration(d); break;
                    case Assignment a: CheckAssignment(a); break;
                    case ExpressionStatement e: CheckExpressionStatement(e); break;
                    case IfStatement i: CheckIf(i); break;
                    case WhileStatement w: CheckWhile(w); break;
                    case ForStatement f: CheckFor(f); break;
                    case RowStatement r: CheckRow(r.Row); break;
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
                case Assignment a: Calls(a.Value, calls); break;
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
                if (c != s.WaitCall && c.Function != null && c.Function.ReturnType == TinyType.Void)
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
            }
        }

        /// <summary>
        /// A row's line declares its variable. A computed [Out] value is checked first, like a local's
        /// initializer, so it sees only what is declared above the row.
        /// </summary>
        void CheckRow(HeaderRow row)
        {
            Expression computed = row.Computed;
            bool fork = computed is ForkExpression;
            if (fork) Error(computed.Span, "An [Out] row's value can't be a fork");
            else if (computed != null) CheckExpression(computed);
            CheckHeaderRow(row);
            if (computed != null && !fork && row.Symbol != null) Convert(computed, row.Symbol.Type);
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
            bool isRef = false;
            Expression init = d.Initializer;
            if (init is RefExpression)
            {
                isRef = true;
                init.Type = init.ConvertedType = type;
                if (_scope.Depth != 0)
                    Error(init.Span, "@Ref variables must be declared at the top level of the code, not inside a block");
                else if (!type.IsError && type.Kind != TypeKind.Reference)
                    Error(init.Span, $"@Ref needs a reference type, but '{type.Name}' is not one");
            }
            else if (init is ForkExpression fork)
            {
                CheckFork(fork);
                if (!type.IsError && type != TinyType.Task)
                    Error(d.TypeName.Span, $"'fork' gives a task, so '{d.Name.Text}' must be declared as 'task', not '{type.Name}'");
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

        void CheckAssignment(Assignment a)
        {
            VariableSymbol target = FindVariable(a.Target.Text);
            if (target == null)
            {
                if (_schema.FindGlobal(a.Target.Text) != null)
                    Error(a.Target.Span, $"'{a.Target.Text}' is a read-only global");
                else
                    ReportUnknownName(a.Target);
            }
            a.Symbol = target;
            if (target != null && target == _progress) UseProgress(a.Target.Span);
            if (target != null && target.IsRef)
                Error(a.Target.Span, $"'{a.Target.Text}' is a @Ref variable: its object is set in the Inspector, and the code can't change it");
            TinyType targetType = target != null ? target.Type : TinyType.Error;

            Expression value = a.Value;
            if (value is RefExpression)
            {
                value.Type = value.ConvertedType = TinyType.Error; // reported by the parser
                return;
            }
            if (value is ForkExpression fork)
            {
                CheckFork(fork);
                if (a.Operator != AssignmentOperator.Assign)
                    Error(a.OperatorSpan, "A fork can only be assigned with '='");
                else if (!targetType.IsError && targetType != TinyType.Task)
                    Error(fork.Span, $"'fork' gives a task, but '{a.Target.Text}' is {Article(targetType)}");
                return;
            }

            if (a.Operator == AssignmentOperator.Increment || a.Operator == AssignmentOperator.Decrement)
            {
                value.Type = value.ConvertedType = TinyType.Int;
                if (!targetType.IsError && targetType != TinyType.Int && targetType != TinyType.Float)
                    Error(a.OperatorSpan, $"'{(a.Operator == AssignmentOperator.Increment ? "++" : "--")}' works only on int and float variables, but '{a.Target.Text}' is {Article(targetType)}");
                return;
            }

            CheckExpression(value);
            if (a.Operator == AssignmentOperator.Assign)
            {
                Convert(value, targetType);
                return;
            }

            if (targetType.IsError || value.Type.IsError) return;
            if (!RequireValue(value)) return;

            if (a.Operator == AssignmentOperator.Add && targetType == TinyType.String)
            {
                if (!RequireTyped(value)) return;
                value.ConvertedType = value.Type;
                a.IsStringConcat = true;
                return;
            }

            var left = new NameExpression { Name = a.Target, Span = a.Target.Span, Variable = target, Type = targetType, ConvertedType = targetType };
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

        static BinaryOperator ToBinary(AssignmentOperator op)
        {
            switch (op)
            {
                case AssignmentOperator.Add: return BinaryOperator.Add;
                case AssignmentOperator.Subtract: return BinaryOperator.Subtract;
                case AssignmentOperator.Multiply: return BinaryOperator.Multiply;
                default: return BinaryOperator.Divide;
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
                    e.Type = e.ConvertedType = TinyType.Error;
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
            if (condition.Type == TinyType.Void || ConversionCost(condition, TinyType.Bool) < 0)
            {
                Error(condition.Span, $"The condition of '{keyword}' must be a bool, not {Article(condition.Type)}");
                return;
            }
            ApplyConversion(condition, TinyType.Bool);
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
            CheckBlock(s.Body);
        }

        void CheckFor(ForStatement s)
        {
            PushScope(); // the loop variable lives here, outside the body
            if (s.Initializer != null) CheckStatement(s.Initializer, true);
            CheckCondition(s.Condition, "for");
            if (s.Step != null) CheckStatement(s.Step, true);
            CheckBlock(s.Body);
            PopScope();
        }

        void CheckFork(ForkExpression fork)
        {
            fork.Type = fork.ConvertedType = TinyType.Task;
            bool reported = false;
            if (!IsCoroutine && _suppressCoroutineErrors == 0)
            {
                Error(new TextSpan(fork.Span.Start, 4, fork.Span.Line, fork.Span.Column),
                    "'fork' is only allowed in a TinyCoroutine");
                reported = true;
            }
            if (reported) _suppressCoroutineErrors++;
            _forks.Add(fork);
            try
            {
                if (fork.Body != null) CheckBlock(fork.Body);
            }
            finally
            {
                _forks.RemoveAt(_forks.Count - 1);
                if (reported) _suppressCoroutineErrors--;
            }
        }

        // ---- Expressions --------------------------------------------------------------------

        TinyType CheckExpression(Expression e)
        {
            TinyType t = CheckExpressionCore(e);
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
                        case LiteralKind.Int: return TinyType.Int;
                        case LiteralKind.Float: return TinyType.Float;
                        case LiteralKind.Bool: return TinyType.Bool;
                        default: return TinyType.String;
                    }

                case NameExpression name:
                {
                    VariableSymbol v = FindVariable(name.Name.Text);
                    if (v != null)
                    {
                        if (v == _progress) UseProgress(name.Span);
                        v.IsRead = true;
                        name.Variable = v;
                        return v.Type;
                    }
                    GlobalSymbol g = _schema.FindGlobal(name.Name.Text);
                    if (g != null)
                    {
                        name.Global = g;
                        return g.Type;
                    }
                    ReportUnknownName(name.Name);
                    return TinyType.Error;
                }

                case CallExpression call:
                    CheckCall(call, false);
                    return call.Type;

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
                    return ok ? TinyType.UntypedVector : TinyType.Error;
                }

                case ForkExpression fork:
                    // The parser only lets fork appear where it belongs; be defensive anyway.
                    CheckFork(fork);
                    return TinyType.Task;

                default: // ErrorExpression, RefExpression in a wrong place (already reported)
                    return TinyType.Error;
            }
        }

        void CheckCall(CallExpression call, bool isStatement)
        {
            foreach (Expression arg in call.Arguments) CheckExpression(arg);
            call.Type = call.ConvertedType = TinyType.Error;

            string name = call.Name.Text;
            IReadOnlyList<FunctionSymbol> candidates = _schema.FindFunctions(name);
            if (candidates.Count == 0)
            {
                if (FindVariable(name) != null || _schema.FindGlobal(name) != null)
                    Error(call.Name.Span, $"'{name}' is a variable, not a function");
                else if (_schema.FindType(name) != null && _schema.FindType(name).Constructors.Count > 0)
                    Error(call.Name.Span, $"'{name}' is a type. Write a vector literal instead, for example {name} v = (1, 2)");
                else if (_schema.FindType(name) != null)
                    Error(call.Name.Span, $"'{name}' is a type, not a function");
                else
                    Error(call.Name.Span, $"Unknown function '{name}'");
                return;
            }

            FunctionSymbol fn = ResolveOverload(candidates, call.Arguments, call.Name, $"'{name}'");
            if (fn == null)
            {
                TinyType common = candidates[0].ReturnType;
                foreach (FunctionSymbol c in candidates)
                    if (c.ReturnType != common) common = TinyType.Error;
                call.Type = call.ConvertedType = common == TinyType.Void ? TinyType.Error : common;
                return;
            }

            call.Function = fn;
            call.Type = call.ConvertedType = fn.ReturnType;
            for (int i = 0; i < call.Arguments.Count; i++)
                ApplyConversion(call.Arguments[i], fn.ParameterTypeAt(i));

            if (fn.Kind == FunctionKind.Normal) return;
            if (!IsCoroutine)
            {
                if (_suppressCoroutineErrors == 0)
                    Error(call.Name.Span, fn.Kind == FunctionKind.Wait
                        ? $"'{name}' is only allowed in a TinyCoroutine"
                        : $"'{name}' is a coroutine, so it can only be called in a TinyCoroutine");
            }
            else if (_waitHost == null)
            {
                Error(call.Name.Span, $"'{name}' waits, and {_noWaitReason}");
            }
            else if (_waitHost.WaitCall != null)
            {
                Error(call.Name.Span, $"Only one wait per statement: '{_waitHost.WaitCall.Name.Text}' is already in it");
            }
            else
            {
                _waitHost.WaitCall = call;
            }
        }

        /// <summary>
        /// Picks the candidate with the fewest implicit conversions. Reports and returns null when
        /// nothing fits or two candidates fit equally well. Returns null silently when an argument
        /// already has an error.
        /// </summary>
        FunctionSymbol ResolveOverload(IReadOnlyList<FunctionSymbol> candidates, List<Expression> args, NameToken at, string what)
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
                string count = only.IsVariadic ? $"at least {only.Parameters.Length}" : only.Parameters.Length.ToString();
                Error(at.Span, $"{what} takes {count} argument{(only.Parameters.Length == 1 && !only.IsVariadic ? "" : "s")}, but {args.Count} {(args.Count == 1 ? "was" : "were")} given");
                return null;
            }

            var sb = new StringBuilder();
            sb.Append("No version of ").Append(what).Append(" takes (");
            for (int i = 0; i < args.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(args[i].Type.Name);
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
            if (t.IsError || !RequireValue(u.Operand)) return TinyType.Error;
            string op = LanguageSchema.OperatorText(u.Operator);

            if (u.Operator == UnaryOperator.Not)
            {
                if (ConversionCost(u.Operand, TinyType.Bool) >= 0)
                {
                    ApplyConversion(u.Operand, TinyType.Bool);
                    return TinyType.Bool;
                }
                Error(u.OperatorSpan, $"'!' needs a bool, not {Article(t)}");
                return TinyType.Error;
            }

            if (t.IsNumeric) return t;
            IReadOnlyList<FunctionSymbol> ops = _schema.FindOperators(u.Operator);
            if (ops.Count > 0)
            {
                FunctionSymbol fn = PickSilently(ops, new List<Expression> { u.Operand });
                if (fn != null)
                {
                    u.OperatorFunction = fn;
                    ApplyConversion(u.Operand, fn.Parameters[0]);
                    return fn.ReturnType;
                }
            }
            if (t == TinyType.UntypedVector) { RequireTyped(u.Operand); return TinyType.Error; }
            Error(u.OperatorSpan, $"Operator '{op}' can't be applied to {Article(t)}");
            return TinyType.Error;
        }

        /// <summary>Sets b.Type (and the conversions of both sides). Both sides must be checked already.</summary>
        void CheckBinaryOperator(BinaryExpression b, string opText)
        {
            b.Type = b.ConvertedType = TinyType.Error;
            Expression l = b.Left, r = b.Right;
            if (l.Type.IsError || r.Type.IsError) return;
            bool lv = RequireValue(l), rv = RequireValue(r);
            if (!lv || !rv) return;
            TinyType lt = l.Type, rt = r.Type;
            TinyType result = TinyType.Error;

            switch (b.Operator)
            {
                case BinaryOperator.And:
                case BinaryOperator.Or:
                    if (ConversionCost(l, TinyType.Bool) >= 0 && ConversionCost(r, TinyType.Bool) >= 0)
                    {
                        ApplyConversion(l, TinyType.Bool);
                        ApplyConversion(r, TinyType.Bool);
                        result = TinyType.Bool;
                    }
                    else
                    {
                        Error(b.OperatorSpan, $"'{opText}' needs bool values on both sides, not {lt.Name} and {rt.Name}");
                        return;
                    }
                    break;

                case BinaryOperator.Add when lt == TinyType.String || rt == TinyType.String:
                    if (!RequireTyped(l) || !RequireTyped(r)) return;
                    b.IsStringConcat = true;
                    result = TinyType.String;
                    break;

                default:
                    if (lt == TinyType.UntypedVector && rt == TinyType.UntypedVector)
                    {
                        RequireTyped(l);
                        return;
                    }
                    result = ResolveBuiltInBinary(b, lt, rt);
                    if (result == null)
                    {
                        IReadOnlyList<FunctionSymbol> ops = _schema.FindOperators(b.Operator);
                        FunctionSymbol fn = ops.Count > 0 ? PickSilently(ops, new List<Expression> { l, r }) : null;
                        if (fn != null)
                        {
                            b.OperatorFunction = fn;
                            ApplyConversion(l, fn.Parameters[0]);
                            ApplyConversion(r, fn.Parameters[1]);
                            result = fn.ReturnType;
                        }
                    }
                    if (result == null)
                    {
                        if (lt == TinyType.UntypedVector) { RequireTyped(l); return; }
                        if (rt == TinyType.UntypedVector) { RequireTyped(r); return; }
                        Error(b.OperatorSpan, $"Operator '{opText}' can't be applied to {lt.Name} and {rt.Name}");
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
            TinyType common = lt == TinyType.Int && rt == TinyType.Int ? TinyType.Int : TinyType.Float;
            switch (b.Operator)
            {
                case BinaryOperator.Add:
                case BinaryOperator.Subtract:
                case BinaryOperator.Multiply:
                case BinaryOperator.Divide:
                case BinaryOperator.Modulo:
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
                    return TinyType.Bool;

                case BinaryOperator.Equal:
                case BinaryOperator.NotEqual:
                    if (numeric)
                    {
                        ApplyConversion(l, common);
                        ApplyConversion(r, common);
                        return TinyType.Bool;
                    }
                    if (lt != TinyType.UntypedVector && ConversionCost(r, lt) >= 0)
                    {
                        ApplyConversion(r, lt);
                        return TinyType.Bool;
                    }
                    if (rt != TinyType.UntypedVector && ConversionCost(l, rt) >= 0)
                    {
                        ApplyConversion(l, rt);
                        return TinyType.Bool;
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
            if (a.IsError || b.IsError) return TinyType.Error;
            bool av = RequireValue(c.WhenTrue), bv = RequireValue(c.WhenFalse);
            if (!av || !bv) return TinyType.Error;

            if (a == TinyType.UntypedVector && b == TinyType.UntypedVector) return TinyType.UntypedVector;
            if (a == b) return a;
            if (a.IsNumeric && b.IsNumeric)
            {
                ApplyConversion(c.WhenTrue, TinyType.Float);
                ApplyConversion(c.WhenFalse, TinyType.Float);
                return TinyType.Float;
            }
            if (a != TinyType.UntypedVector && ConversionCost(c.WhenFalse, a) >= 0 && (b == TinyType.UntypedVector || ConversionCost(c.WhenTrue, b) < 0))
            {
                ApplyConversion(c.WhenFalse, a);
                return a;
            }
            if (b != TinyType.UntypedVector && ConversionCost(c.WhenTrue, b) >= 0)
            {
                ApplyConversion(c.WhenTrue, b);
                return b;
            }
            Error(c.Span, $"The two results of '?:' have different types: {a.Name} and {b.Name}");
            return TinyType.Error;
        }

        // ---- Conversions --------------------------------------------------------------------

        bool RequireValue(Expression e)
        {
            if (e.Type != TinyType.Void) return true;
            string name = e is CallExpression call ? $"'{call.Name.Text}'" : "This";
            Error(e.Span, $"{name} doesn't return a value");
            e.Type = e.ConvertedType = TinyType.Error;
            return false;
        }

        bool RequireTyped(Expression e)
        {
            if (e.Type != TinyType.UntypedVector) return true;
            Error(e.Span, "The type of this vector literal is unknown here. Store it in a typed variable first, for example Vector2 v = (1, 2)");
            e.Type = e.ConvertedType = TinyType.Error;
            return false;
        }

        static int ConversionCost(TinyType from, TinyType to)
        {
            if (from.IsError || to.IsError) return 0;
            if (from == to) return 0;
            if (from == TinyType.Int && to == TinyType.Float) return 1;
            if (from == TinyType.Task && to == TinyType.Bool) return 1;
            return -1;
        }

        /// <summary>The cost of implicitly converting e to target: 0 = exact, -1 = impossible.</summary>
        static int ConversionCost(Expression e, TinyType target)
        {
            TinyType t = e.Type;
            if (t == null || t.IsError || target.IsError) return 0;
            if (t != TinyType.UntypedVector) return ConversionCost(t, target);
            if (e is VectorExpression v) return BestConstructor(v, target, out _);
            if (e is ConditionalExpression c)
            {
                int a = ConversionCost(c.WhenTrue, target);
                int b = ConversionCost(c.WhenFalse, target);
                if (a < 0 || b < 0) return -1;
                return a > b ? a : b;
            }
            return -1;
        }

        static int BestConstructor(VectorExpression v, TinyType target, out ConstructorSymbol best)
        {
            best = null;
            int bestCost = -1;
            foreach (ConstructorSymbol ctor in target.Constructors)
            {
                if (ctor.Parameters.Length != v.Elements.Count) continue;
                int total = 1;
                for (int i = 0; i < ctor.Parameters.Length && total >= 0; i++)
                {
                    int c = ConversionCost(v.Elements[i], ctor.Parameters[i]);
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
            if (e.Type == TinyType.UntypedVector)
            {
                if (e is VectorExpression v)
                {
                    BestConstructor(v, target, out ConstructorSymbol ctor);
                    if (ctor == null) return;
                    v.Constructor = ctor;
                    for (int i = 0; i < v.Elements.Count; i++) ApplyConversion(v.Elements[i], ctor.Parameters[i]);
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

        /// <summary>Converts e to target, or reports why it can't.</summary>
        void Convert(Expression e, TinyType target)
        {
            if (e.Type.IsError || target.IsError) return;
            if (!RequireValue(e)) return;
            if (ConversionCost(e, target) >= 0)
            {
                ApplyConversion(e, target);
                return;
            }
            if (e.Type == TinyType.UntypedVector)
            {
                if (e is VectorExpression v && target.Constructors.Count > 0)
                    Error(e.Span, $"Can't make {Article(target)} from this vector literal of {v.Elements.Count} values");
                else
                    Error(e.Span, $"A vector literal can't be {Article(target)}");
                return;
            }
            if (e.Type == TinyType.Float && target == TinyType.Int)
                Error(e.Span, "Cannot convert float to int: there is no automatic rounding (use Round)");
            else
                Error(e.Span, $"Cannot convert {e.Type.Name} to {target.Name}");
        }

        static string Article(TinyType t)
        {
            string n = t.Name;
            if (n.Length == 0) return n;
            char c = char.ToLowerInvariant(n[0]);
            bool vowel = c == 'a' || c == 'e' || c == 'i' || c == 'o' || c == 'u';
            return (vowel ? "an " : "a ") + n;
        }
    }
}
