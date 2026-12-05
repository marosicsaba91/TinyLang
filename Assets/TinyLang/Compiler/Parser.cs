using System.Collections.Generic;

namespace Tiny.Compiler
{
    /// <summary>
    /// Recursive-descent parser with precedence climbing for expressions. Never throws: errors are
    /// reported, the parser resynchronizes at the end of the statement, and placeholders
    /// (<see cref="ErrorStatement"/>, <see cref="ErrorExpression"/>) fill the gaps.
    ///
    /// Precedence, lowest first (same order as C#):
    ///   ?:  (right-associative)
    ///   |   ||
    ///   &amp;   &amp;&amp;
    ///   ==  !=
    ///   &lt;  &lt;=  &gt;  &gt;=
    ///   +  -
    ///   *  /  %
    ///   unary !  -
    /// </summary>
    public sealed class Parser
    {
        /// <summary>Maximum nesting of blocks and brackets, and maximum height of one expression tree.</summary>
        public const int MaxDepth = 128;

        readonly List<Token> _tokens;
        readonly DiagnosticBag _diagnostics;
        int _pos;
        int _depth;
        int _lastErrorStart = -1;
        bool _tooDeep;
        // Index of the first token of the statement being parsed. A token that starts a new line
        // only ends a statement when it is not that statement's own first token.
        int _statementStart;
        /// <summary>The script being parsed: [In] / [Out] rows found among the top-level lines go to its header.</summary>
        Script _script;

        Parser(List<Token> tokens, DiagnosticBag diagnostics)
        {
            _tokens = tokens;
            _diagnostics = diagnostics;
        }

        public static Script Parse(string text, DiagnosticBag diagnostics)
        {
            List<Token> tokens = Lexer.Tokenize(text, diagnostics);
            return new Parser(tokens, diagnostics).ParseScript();
        }

        // ---- Token helpers ------------------------------------------------------------------

        Token Current => _tokens[_pos];
        Token Peek(int offset) => _tokens[_pos + offset < _tokens.Count ? _pos + offset : _tokens.Count - 1];
        Token Previous => _pos > 0 ? _tokens[_pos - 1] : _tokens[0];

        Token Next()
        {
            Token t = Current;
            if (t.Kind != TokenKind.EndOfFile) _pos++;
            return t;
        }

        bool Match(TokenKind kind)
        {
            if (Current.Kind != kind) return false;
            Next();
            return true;
        }

        Token Expect(TokenKind kind, string what)
        {
            if (Current.Kind == kind) return Next();
            ReportExpected(what);
            return null;
        }

        TextSpan From(Token first) => TextSpan.Cover(first.Span, _pos > 0 ? Previous.Span : first.Span);

        /// <summary>Where a missing token should be reported: right after the previous token when the line ended.</summary>
        TextSpan MissingSpan()
        {
            Token cur = Current;
            if ((cur.Kind == TokenKind.NewLine || cur.Kind == TokenKind.EndOfFile || (cur.PrecededByNewLine && _pos > _statementStart)) && _pos > 0)
            {
                Token prev = Previous;
                return new TextSpan(prev.Span.End, 0, prev.Span.Line, prev.Span.Column + prev.Span.Length);
            }
            return cur.Span;
        }

        void ReportExpected(string what)
        {
            Token cur = Current;
            TextSpan span = MissingSpan();
            if (span.Length == 0 || cur.Kind == TokenKind.EndOfFile)
                Error(span, $"Expected {what}");
            else
                Error(span, $"Expected {what}, found {Describe(cur)}");
        }

        static string Describe(Token t)
        {
            switch (t.Kind)
            {
                case TokenKind.NewLine: return "the end of the line";
                case TokenKind.EndOfFile: return "the end of the code";
                case TokenKind.StringLiteral: return "a string";
                default: return $"'{t.Text}'";
            }
        }

        void Error(TextSpan span, string message)
        {
            if (_tooDeep) return;
            if (span.Start == _lastErrorStart) return; // one error per position: no cascades
            _lastErrorStart = span.Start;
            _diagnostics.Error(span, message);
        }

        bool EnterDepth()
        {
            if (_depth >= MaxDepth)
            {
                if (!_tooDeep)
                {
                    Error(Current.Span, "The code is nested too deeply");
                    _tooDeep = true;
                }
                _pos = _tokens.Count - 1; // give up on the rest: it can't be checked anyway
                return false;
            }
            _depth++;
            return true;
        }

        void SkipSeparators()
        {
            while (Current.Kind == TokenKind.NewLine || Current.Kind == TokenKind.Semicolon) Next();
        }

        void SkipNewLines()
        {
            while (Current.Kind == TokenKind.NewLine) Next();
        }

        bool AtStatementEnd => IsStatementEnd(Current.Kind) || (Current.PrecededByNewLine && _pos > _statementStart);

        static bool IsStatementEnd(TokenKind k) =>
            k == TokenKind.NewLine || k == TokenKind.Semicolon || k == TokenKind.EndOfFile ||
            k == TokenKind.Indent || k == TokenKind.Dedent;

        /// <summary>The line ends and the next one is indented: a block follows.</summary>
        bool AtBlockStart => Current.Kind == TokenKind.Indent ||
                             (Current.Kind == TokenKind.NewLine && Peek(1).Kind == TokenKind.Indent);

        void ExpectStatementEnd()
        {
            if (AtStatementEnd) return;
            Token cur = Current;
            Error(cur.Span, $"Expected the end of the statement, found {Describe(cur)}");
            SkipRestOfStatement();
        }

        /// <summary>Skips to the end of the statement. A block under it is parsed as its own (unexpected) block.</summary>
        void SkipRestOfStatement()
        {
            while (!AtStatementEnd) Next();
        }

        static TNode WithHeight<TNode>(TNode node, params Node[] children) where TNode : Node
        {
            int h = 0;
            foreach (Node c in children)
                if (c != null && c.Height > h) h = c.Height;
            node.Height = h + 1;
            return node;
        }

        Expression CheckHeight(Expression e)
        {
            if (e.Height <= MaxDepth) return e;
            if (!_tooDeep)
            {
                Error(e.Span, "This expression is too complex");
                _tooDeep = true;
            }
            return new ErrorExpression { Span = e.Span };
        }

        // ---- Script and header --------------------------------------------------------------

        Script ParseScript()
        {
            var script = new Script();
            _script = script;
            Token first = Current;
            ParseStatements(script.Statements, false);
            script.Span = TextSpan.Cover(first.Span, Current.Span);
            return script;
        }

        /// <summary>[In] Type name = literal. Returns null when the row is too broken to use.</summary>
        HeaderRow ParseHeaderRow()
        {
            Token open = Next(); // [
            var row = new HeaderRow();
            Token kind = Current;
            if (kind.Kind == TokenKind.Identifier && (kind.Text == "In" || kind.Text == "Out"))
            {
                row.IsOutput = kind.Text == "Out";
                Next();
            }
            else
            {
                Error(kind.Span, "Expected In or Out: [In] or [Out]");
                SkipRestOfStatement();
                return null;
            }
            if (Expect(TokenKind.CloseBracket, "']'") == null) { SkipRestOfStatement(); return null; }

            Token type = Expect(TokenKind.Identifier, "a type name");
            if (type == null) { SkipRestOfStatement(); return null; }
            if (Current.Kind == TokenKind.Assign || IsStatementEnd(Current.Kind))
            {
                // "[Out] result = 5": the attribute only goes on the line that declares the row.
                Error(TextSpan.Cover(open.Span, type.Span), $"[In] and [Out] only go on the line that declares the row, with its type: [{kind.Text}] Type {type.Text}. Other lines use the name alone");
                SkipRestOfStatement();
                return null;
            }
            Token name = ExpectName();
            if (name == null) { SkipRestOfStatement(); return null; }
            row.TypeName = new NameToken(type.Text, type.Span);
            row.Name = new NameToken(name.Text, name.Span);

            if (Match(TokenKind.Assign))
                row.Default = ParseInitializer(true);
            row.Span = From(open);
            return row;
        }

        Token ExpectName()
        {
            Token t = Current;
            if (t.Kind == TokenKind.Identifier) return Next();
            if (IsKeywordToken(t.Kind))
            {
                Error(t.Span, $"'{t.Text}' is a keyword and can't be used as a name");
                return Next();
            }
            ReportExpected("a name");
            return null;
        }

        static bool IsKeywordToken(TokenKind k) =>
            k == TokenKind.If || k == TokenKind.Else || k == TokenKind.While || k == TokenKind.For ||
            k == TokenKind.Fork || k == TokenKind.Return || k == TokenKind.True || k == TokenKind.False;

        // ---- Statements ---------------------------------------------------------------------

        Statement ParseStatement()
        {
            if (!EnterDepth()) return new ErrorStatement { Span = Current.Span };
            int savedStart = _statementStart;
            _statementStart = _pos;
            try
            {
                Token first = Current;
                switch (first.Kind)
                {
                    case TokenKind.If: return ParseIf();
                    case TokenKind.While: return ParseWhile();
                    case TokenKind.For: return ParseFor();
                    case TokenKind.Return: return new ReturnStatement { Span = Next().Span };
                    case TokenKind.OpenBracket:
                        Error(first.Span, "[In] and [Out] rows can't be inside a block: write them with no indentation");
                        ParseHeaderRow();
                        return new ErrorStatement { Span = From(first) };
                    case TokenKind.Else:
                        Error(first.Span, "'else' without a matching 'if'");
                        Next();
                        if (Current.Kind == TokenKind.If) ParseIf();
                        else if (AtBlockStart) ParseBlock();
                        return new ErrorStatement { Span = From(first) };
                    default:
                        return ParseSimpleStatement(true);
                }
            }
            finally
            {
                _statementStart = savedStart;
                _depth--;
            }
        }

        static bool IsAssignmentOperator(TokenKind k) =>
            k == TokenKind.Assign || k == TokenKind.PlusAssign || k == TokenKind.MinusAssign ||
            k == TokenKind.StarAssign || k == TokenKind.SlashAssign;

        /// <summary>A declaration, an assignment, a call or a fork.</summary>
        Statement ParseSimpleStatement(bool allowDeclaration)
        {
            Token first = Current;
            TokenKind next = Peek(1).Kind;

            bool isDeclaration = first.Kind == TokenKind.Identifier &&
                (next == TokenKind.Identifier ||
                 (IsKeywordToken(next) && (Peek(2).Kind == TokenKind.Assign || IsStatementEnd(Peek(2).Kind))));
            if (isDeclaration)
            {
                if (!allowDeclaration) Error(first.Span, "A declaration is not allowed here");
                return ParseDeclaration();
            }

            if (first.Kind == TokenKind.Identifier && IsAssignmentOperator(next))
                return ParseAssignment();

            if (first.Kind == TokenKind.Identifier && (next == TokenKind.PlusPlus || next == TokenKind.MinusMinus))
                return ParseIncrement();

            if ((first.Kind == TokenKind.PlusPlus || first.Kind == TokenKind.MinusMinus) && next == TokenKind.Identifier)
            {
                // ++x: read it as x++ so the rest checks normally.
                Token op = Next();
                Token name = Next();
                Error(op.Span, $"'{op.Text}' goes after the variable: write {name.Text}{op.Text}");
                return Increment(name, op);
            }

            if (first.Kind == TokenKind.Fork)
            {
                Expression fork = ParseFork();
                return new ExpressionStatement { Expression = fork, Span = From(first) };
            }

            Expression e = ParseExpression();
            if (e is CallExpression || e is ErrorExpression)
                return new ExpressionStatement { Expression = e, Span = From(first) };

            if (e is BinaryExpression b && b.Operator == BinaryOperator.Equal && b.Left is NameExpression)
                Error(e.Span, "Only declarations, assignments and calls can be statements. Did you mean '=' instead of '=='?");
            else
                Error(e.Span, "Only declarations, assignments and calls can be statements");
            return new ErrorStatement { Span = From(first) };
        }

        Statement ParseDeclaration()
        {
            Token type = Next();
            Token name = ExpectName();
            var decl = new VariableDeclaration
            {
                TypeName = new NameToken(type.Text, type.Span),
                Name = new NameToken(name.Text, name.Span),
            };
            if (Match(TokenKind.Assign))
            {
                decl.Initializer = ParseInitializer(true);
            }
            else if (IsAssignmentOperator(Current.Kind))
            {
                // "int o += g": the variable keeps its value between runs, so it can be worked on as it is declared.
                Token op = Next();
                var a = new Assignment
                {
                    Target = decl.Name,
                    OperatorSpan = op.Span,
                    Operator = ToAssignmentOperator(op.Kind),
                };
                a.Value = ParseInitializer(false);
                a.Span = From(type);
                decl.Compound = a;
            }
            decl.Span = From(type);
            return decl;
        }

        Statement ParseAssignment()
        {
            Token target = Next();
            Token op = Next();
            var a = new Assignment
            {
                Target = new NameToken(target.Text, target.Span),
                OperatorSpan = op.Span,
            };
            a.Operator = ToAssignmentOperator(op.Kind);
            a.Value = ParseInitializer(false);
            a.Span = From(target);
            return a;
        }

        static AssignmentOperator ToAssignmentOperator(TokenKind kind)
        {
            switch (kind)
            {
                case TokenKind.PlusAssign: return AssignmentOperator.Add;
                case TokenKind.MinusAssign: return AssignmentOperator.Subtract;
                case TokenKind.StarAssign: return AssignmentOperator.Multiply;
                case TokenKind.SlashAssign: return AssignmentOperator.Divide;
                default: return AssignmentOperator.Assign;
            }
        }

        /// <summary>x++ or x--: a statement on its own, like an assignment.</summary>
        Statement ParseIncrement()
        {
            Token target = Next();
            Token op = Next();
            return Increment(target, op);
        }

        Statement Increment(Token target, Token op)
        {
            return new Assignment
            {
                Target = new NameToken(target.Text, target.Span),
                Operator = op.Kind == TokenKind.PlusPlus ? AssignmentOperator.Increment : AssignmentOperator.Decrement,
                OperatorSpan = op.Span,
                // The implied 1, placed right after the operator.
                Value = new LiteralExpression
                {
                    Kind = LiteralKind.Int,
                    Value = 1,
                    Span = new TextSpan(op.Span.End, 0, op.Span.Line, op.Span.Column + op.Span.Length),
                },
                Span = TextSpan.Cover(target.Span, op.Span),
            };
        }

        /// <summary>The value after '=': an expression, a fork, or (for declarations) @Ref.</summary>
        Expression ParseInitializer(bool allowRef)
        {
            Token t = Current;
            if (t.Kind == TokenKind.Ref)
            {
                Next();
                if (!allowRef)
                    Error(t.Span, "@Ref can only be the value of a declaration: Type name = @Ref");
                return new RefExpression { Span = t.Span };
            }
            if (t.Kind == TokenKind.Fork) return ParseFork();
            return ParseExpression();
        }

        /// <summary>
        /// 'fork' ends its line; the forked code is the indented block under it. Nothing may follow it
        /// on the same line, not even a call: "task t = fork WaitSeconds(5)" is an error.
        /// </summary>
        Expression ParseFork()
        {
            Token fork = Next();
            if (AtBlockStart)
            {
                Block body = ParseBlock();
                return new ForkExpression { Body = body, Span = From(fork) };
            }
            if (!AtStatementEnd)
            {
                Token first = Current;
                Error(first.Span, "Nothing can follow 'fork' on its line: put the forked code in an indented block under it");
                SkipRestOfStatement();
                // A block under the line is still the fork's body, so it isn't reported as unexpected.
                if (AtBlockStart) ParseBlock();
                return new ErrorExpression { Span = From(fork) };
            }
            Error(MissingSpan(), "'fork' needs an indented block under it");
            return new ErrorExpression { Span = fork.Span };
        }

        
        /// <summary>
        /// Statements up to the end of the block (a Dedent) or of the script. An indented line that
        /// no 'if', 'while', 'for' or 'fork' opened is reported, and its statements are kept.
        /// </summary>
        void ParseStatements(List<Statement> statements, bool inBlock)
        {
            SkipSeparators();
            while (Current.Kind != TokenKind.EndOfFile)
            {
                int start = _pos;
                if (Current.Kind == TokenKind.Dedent)
                {
                    if (inBlock) return;
                    Next(); // can't happen: the lexer balances Indent and Dedent
                    SkipSeparators();
                    continue;
                }
                if (Current.Kind == TokenKind.Indent)
                {
                    Error(Current.Span, "Unexpected indentation: only the lines under 'if', 'else', 'while', 'for' or 'fork' are indented");
                    statements.AddRange(ParseIndentedBlock().Statements);
                    SkipSeparators();
                    continue;
                }
                if (!inBlock && Current.Kind == TokenKind.OpenBracket)
                {
                    // An [In] / [Out] row: any top-level line, in any place among the code lines.
                    _statementStart = _pos;
                    HeaderRow row = ParseHeaderRow();
                    if (row != null)
                    {
                        _script.Header.Add(row);
                        // An [Out] row's value may be computed (checked and run at the row's line).
                        if (row.IsOutput && row.Default != null && !(row.Default is RefExpression) && !TypeChecker.IsLiteral(row.Default))
                        {
                            row.Computed = row.Default;
                            row.Default = null;
                        }
                        // The row's line is also a statement: its value is given where it stands.
                        row.Statement = new RowStatement { Row = row, Span = row.Span };
                        statements.Add(row.Statement);
                    }
                }
                else
                {
                    Statement s = ParseStatement();
                    if (s != null) statements.Add(s);
                }
                ExpectStatementEnd();
                SkipSeparators();
                if (_pos == start) Next();
            }
        }

        /// <summary>The body of 'if', 'else', 'while', 'for' or 'fork': the indented lines under it.</summary>
        Block ParseBlock()
        {
            if (AtBlockStart)
            {
                if (Current.Kind == TokenKind.NewLine) Next();
                return ParseIndentedBlock();
            }
            var block = new Block();
            Token at = Current;
            ReportExpected("an indented block on the next line");
            // Recovery: treat a statement on the same line as the body.
            if (!AtStatementEnd && Current.Kind != TokenKind.Else)
            {
                Statement s = ParseStatement();
                if (s != null) block.Statements.Add(s);
            }
            block.Span = From(at);
            return block;
        }

        /// <summary>From an Indent to its Dedent.</summary>
        Block ParseIndentedBlock()
        {
            var block = new Block();
            Token open = Current;
            if (!EnterDepth())
            {
                block.Span = open.Span;
                return block;
            }
            try
            {
                Next(); // Indent
                ParseStatements(block.Statements, true);
                block.Span = block.Statements.Count > 0
                    ? TextSpan.Cover(open.Span, block.Statements[block.Statements.Count - 1].Span)
                    : open.Span;
                Match(TokenKind.Dedent);
                return block;
            }
            finally
            {
                _depth--;
            }
        }

        Expression ParseCondition(string keyword)
        {
            if (Current.Kind == TokenKind.OpenParen)
            {
                Next();
                Expression c = ParseExpression();
                Expect(TokenKind.CloseParen, "')'");
                return c;
            }
            ReportExpected($"'(' after '{keyword}'");
            if (AtStatementEnd)
                return new ErrorExpression { Span = Current.Span };
            return ParseExpression();
        }

        Statement ParseIf()
        {
            Token first = Current;
            var stmt = new IfStatement();
            Token kw = Next();
            stmt.Branches.Add(new IfBranch { KeywordSpan = kw.Span, Condition = ParseCondition("if"), Body = ParseBlock() });

            while (true)
            {
                int save = _pos;
                SkipNewLines();
                if (Current.Kind != TokenKind.Else)
                {
                    _pos = save;
                    break;
                }
                Token elseTok = Next();
                if (Current.Kind == TokenKind.If)
                {
                    Token ifTok = Next();
                    stmt.Branches.Add(new IfBranch
                    {
                        KeywordSpan = TextSpan.Cover(elseTok.Span, ifTok.Span),
                        Condition = ParseCondition("if"),
                        Body = ParseBlock(),
                    });
                    continue;
                }
                stmt.Else = ParseBlock();
                break;
            }
            stmt.Span = From(first);
            return stmt;
        }

        Statement ParseWhile()
        {
            Token first = Next();
            var stmt = new WhileStatement { Condition = ParseCondition("while") };
            stmt.Body = ParseBlock();
            stmt.Span = From(first);
            return stmt;
        }

        Statement ParseFor()
        {
            Token first = Next();
            var stmt = new ForStatement();
            if (Expect(TokenKind.OpenParen, "'(' after 'for'") == null)
            {
                SkipUntilBlock();
                stmt.Body = ParseBlock();
                stmt.Span = From(first);
                return stmt;
            }

            if (Current.Kind != TokenKind.Semicolon && Current.Kind != TokenKind.CloseParen)
                stmt.Initializer = ParseSimpleStatement(true);
            if (Expect(TokenKind.Semicolon, "';' after the loop's start") == null) SkipForPart();

            if (Current.Kind != TokenKind.Semicolon && Current.Kind != TokenKind.CloseParen)
                stmt.Condition = ParseExpression();
            if (Expect(TokenKind.Semicolon, "';' after the loop's condition") == null) SkipForPart();

            if (Current.Kind != TokenKind.CloseParen && !IsStatementEnd(Current.Kind))
                stmt.Step = ParseSimpleStatement(false);
            if (Expect(TokenKind.CloseParen, "')'") == null) SkipUntilBlock();

            stmt.Body = ParseBlock();
            stmt.Span = From(first);
            return stmt;
        }

        void SkipForPart()
        {
            while (Current.Kind != TokenKind.Semicolon && Current.Kind != TokenKind.CloseParen && !AtStatementEnd)
                Next();
            Match(TokenKind.Semicolon);
        }

        void SkipUntilBlock()
        {
            while (!AtStatementEnd) Next();
        }

        // ---- Expressions --------------------------------------------------------------------

        Expression ParseExpression()
        {
            if (!EnterDepth()) return new ErrorExpression { Span = Current.Span };
            try
            {
                return ParseConditional();
            }
            finally
            {
                _depth--;
            }
        }

        Expression ParseConditional()
        {
            Expression condition = ParseBinary(1);
            if (Current.Kind != TokenKind.Question) return condition;
            Next();
            Expression whenTrue = ParseExpression();
            Expect(TokenKind.Colon, "':' in 'condition ? a : b'");
            Expression whenFalse = ParseExpression();
            var e = new ConditionalExpression
            {
                Condition = condition,
                WhenTrue = whenTrue,
                WhenFalse = whenFalse,
                Span = TextSpan.Cover(condition.Span, whenFalse.Span),
            };
            return CheckHeight(WithHeight(e, condition, whenTrue, whenFalse));
        }

        static int Precedence(TokenKind kind, out BinaryOperator op)
        {
            switch (kind)
            {
                case TokenKind.Or: op = BinaryOperator.Or; return 1;
                case TokenKind.And: op = BinaryOperator.And; return 2;
                case TokenKind.Equal: op = BinaryOperator.Equal; return 3;
                case TokenKind.NotEqual: op = BinaryOperator.NotEqual; return 3;
                case TokenKind.Less: op = BinaryOperator.Less; return 4;
                case TokenKind.LessEqual: op = BinaryOperator.LessEqual; return 4;
                case TokenKind.Greater: op = BinaryOperator.Greater; return 4;
                case TokenKind.GreaterEqual: op = BinaryOperator.GreaterEqual; return 4;
                case TokenKind.Plus: op = BinaryOperator.Add; return 5;
                case TokenKind.Minus: op = BinaryOperator.Subtract; return 5;
                case TokenKind.Star: op = BinaryOperator.Multiply; return 6;
                case TokenKind.Slash: op = BinaryOperator.Divide; return 6;
                case TokenKind.Percent: op = BinaryOperator.Modulo; return 6;
                default: op = default; return 0;
            }
        }

        /// <summary>Precedence climbing: every operator is left-associative.</summary>
        Expression ParseBinary(int minPrecedence)
        {
            Expression left = ParseUnary();
            while (true)
            {
                int prec = Precedence(Current.Kind, out BinaryOperator op);
                if (prec == 0 || prec < minPrecedence) return left;
                Token opTok = Next();
                Expression right = ParseBinary(prec + 1);
                var b = new BinaryExpression
                {
                    Operator = op,
                    OperatorSpan = opTok.Span,
                    Left = left,
                    Right = right,
                    Span = TextSpan.Cover(left.Span, right.Span),
                };
                left = CheckHeight(WithHeight(b, left, right));
            }
        }

        Expression ParseUnary()
        {
            Token t = Current;
            if (t.Kind != TokenKind.Bang && t.Kind != TokenKind.Minus) return ParsePrimary();
            if (!EnterDepth()) return new ErrorExpression { Span = t.Span };
            try
            {
                Next();
                Expression operand = ParseUnary();
                // Fold "-literal" so that header defaults like -1 stay literals.
                if (t.Kind == TokenKind.Minus && operand is LiteralExpression lit && t.Span.End == operand.Span.Start)
                {
                    if (lit.Kind == LiteralKind.Int) { lit.Value = -(int)lit.Value; lit.Span = TextSpan.Cover(t.Span, lit.Span); return lit; }
                    if (lit.Kind == LiteralKind.Float) { lit.Value = -(float)lit.Value; lit.Span = TextSpan.Cover(t.Span, lit.Span); return lit; }
                }
                var u = new UnaryExpression
                {
                    Operator = t.Kind == TokenKind.Bang ? UnaryOperator.Not : UnaryOperator.Negate,
                    OperatorSpan = t.Span,
                    Operand = operand,
                    Span = TextSpan.Cover(t.Span, operand.Span),
                };
                return CheckHeight(WithHeight(u, operand));
            }
            finally
            {
                _depth--;
            }
        }

        Expression ParsePrimary()
        {
            Token t = Current;
            switch (t.Kind)
            {
                case TokenKind.IntLiteral:
                    Next();
                    return new LiteralExpression { Kind = LiteralKind.Int, Value = t.Value, Span = t.Span };
                case TokenKind.FloatLiteral:
                    Next();
                    return new LiteralExpression { Kind = LiteralKind.Float, Value = t.Value, Span = t.Span };
                case TokenKind.StringLiteral:
                    Next();
                    return new LiteralExpression { Kind = LiteralKind.String, Value = t.Value, Span = t.Span };
                case TokenKind.True:
                case TokenKind.False:
                    Next();
                    return new LiteralExpression { Kind = LiteralKind.Bool, Value = t.Kind == TokenKind.True, Span = t.Span };

                case TokenKind.Identifier:
                    Next();
                    if (Current.Kind == TokenKind.OpenParen) return ParseCallArguments(t);
                    if (Current.Kind == TokenKind.PlusPlus || Current.Kind == TokenKind.MinusMinus)
                    {
                        Token op = Next();
                        Error(op.Span, $"'{t.Text}{op.Text}' must be a statement on its own line: it has no value");
                    }
                    return new NameExpression { Name = new NameToken(t.Text, t.Span), Span = t.Span };

                case TokenKind.OpenParen:
                    return ParseParenthesized();

                case TokenKind.Ref:
                    Next();
                    Error(t.Span, "@Ref can only be the whole value of a declaration: Type name = @Ref");
                    return new ErrorExpression { Span = t.Span };

                case TokenKind.Fork:
                    Error(t.Span, "'fork' must start a statement or be the whole value of an assignment");
                    ParseFork();
                    return new ErrorExpression { Span = From(t) };

                default:
                    ReportExpected("a value");
                    if (!AtStatementEnd && t.Kind != TokenKind.CloseParen && t.Kind != TokenKind.Comma &&
                        t.Kind != TokenKind.Colon)
                        Next();
                    return new ErrorExpression { Span = t.Span };
            }
        }

        Expression ParseCallArguments(Token name)
        {
            var call = new CallExpression { Name = new NameToken(name.Text, name.Span) };
            Next(); // (
            if (Current.Kind != TokenKind.CloseParen)
            {
                do
                {
                    call.Arguments.Add(ParseExpression());
                } while (Match(TokenKind.Comma));
            }
            Expect(TokenKind.CloseParen, "')'");
            call.Span = From(name);
            return CheckHeight(WithHeight(call, call.Arguments.ToArray()));
        }

        /// <summary>( expression ) or a vector literal (a, b) / (a, b, c).</summary>
        Expression ParseParenthesized()
        {
            Token open = Next();
            if (Current.Kind == TokenKind.CloseParen)
            {
                Next();
                Error(From(open), "Empty '( )' has no value");
                return new ErrorExpression { Span = From(open) };
            }
            Expression first = ParseExpression();
            if (Current.Kind != TokenKind.Comma)
            {
                Expect(TokenKind.CloseParen, "')'");
                return first;
            }
            var vector = new VectorExpression();
            vector.Elements.Add(first);
            while (Match(TokenKind.Comma))
                vector.Elements.Add(ParseExpression());
            Expect(TokenKind.CloseParen, "')'");
            vector.Span = From(open);
            return CheckHeight(WithHeight(vector, vector.Elements.ToArray()));
        }
    }
}
