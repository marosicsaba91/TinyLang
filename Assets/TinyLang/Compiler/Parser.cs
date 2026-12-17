using System.Collections.Generic;

namespace Tiny.Compiler
{
    /// <summary>
    /// Recursive-descent parser with precedence climbing for expressions. Never throws: errors are
    /// reported, the parser resynchronizes at the end of the statement, and placeholders
    /// (<see cref="ErrorStatement"/>, <see cref="ErrorExpression"/>) fill the gaps.
    ///
    /// Precedence, lowest first (C#'s order, plus power):
    ///   ?:  (right-associative)
    ///   |   ||
    ///   &amp;   &amp;&amp;
    ///   ==  !=
    ///   &lt;  &lt;=  &gt;  &gt;=
    ///   +  -
    ///   *  /  %
    ///   ^   (power, right-associative)
    ///   unary !  -   (so -2^2 is 4)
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
        /// <summary>The script being parsed: in / out rows found among the top-level lines go to its header.</summary>
        Script _script;

        static readonly LanguageSchema BuiltInTypes = new();
        readonly LanguageSchema _schema;

        Parser(List<Token> tokens, DiagnosticBag diagnostics, LanguageSchema schema)
        {
            _tokens = tokens;
            _diagnostics = diagnostics;
            _schema = schema ?? BuiltInTypes;
        }

        /// <summary>The schema tells casts from brackets: (Vector2) -v is a cast, (a) - b a subtraction.</summary>
        public static Script Parse(string text, DiagnosticBag diagnostics, LanguageSchema schema = null)
        {
            List<Token> tokens = Lexer.Tokenize(text, diagnostics);
            return new Parser(tokens, diagnostics, schema).ParseScript();
        }

        // ---- Token helpers ------------------------------------------------------------------

        Token Current => _tokens[_pos];
        Token Peek(int offset) => _tokens[_pos + offset < _tokens.Count ? _pos + offset : _tokens.Count - 1];
        Token Previous => _pos > 0 ? _tokens[_pos - 1] : _tokens[0];

        Token Next()
        {
            Token t = Current;
            if (t.kind != TokenKind.EndOfFile) _pos++;
            return t;
        }

        bool Match(TokenKind kind)
        {
            if (Current.kind != kind) return false;
            Next();
            return true;
        }

        Token Expect(TokenKind kind, string what)
        {
            if (Current.kind == kind) return Next();
            ReportExpected(what);
            return null;
        }

        TextSpan From(Token first) => TextSpan.Cover(first.span, _pos > 0 ? Previous.span : first.span);

        /// <summary>Where a missing token should be reported: right after the previous token when the line ended.</summary>
        TextSpan MissingSpan()
        {
            Token cur = Current;
            if ((cur.kind == TokenKind.NewLine || cur.kind == TokenKind.EndOfFile || (cur.PrecededByNewLine && _pos > _statementStart)) && _pos > 0)
            {
                Token prev = Previous;
                return new(prev.span.End, 0, prev.span.Line, prev.span.Column + prev.span.Length);
            }
            return cur.span;
        }

        void ReportExpected(string what)
        {
            Token cur = Current;
            TextSpan span = MissingSpan();
            if (span.Length == 0 || cur.kind == TokenKind.EndOfFile)
                Error(span, $"Expected {what}");
            else
                Error(span, $"Expected {what}, found {Describe(cur)}");
        }

        static string Describe(Token t)
        {
            switch (t.kind)
            {
                case TokenKind.NewLine: return "the end of the line";
                case TokenKind.EndOfFile: return "the end of the code";
                case TokenKind.StringLiteral: return "a string";
                default: return $"'{t.text}'";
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
                    Error(Current.span, "The code is nested too deeply");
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
            while (Current.kind == TokenKind.NewLine || Current.kind == TokenKind.Semicolon) Next();
        }

        void SkipNewLines()
        {
            while (Current.kind == TokenKind.NewLine) Next();
        }

        bool AtStatementEnd => IsStatementEnd(Current.kind) || (Current.PrecededByNewLine && _pos > _statementStart);

        static bool IsStatementEnd(TokenKind k) =>
            k == TokenKind.NewLine || k == TokenKind.Semicolon || k == TokenKind.EndOfFile ||
            k == TokenKind.Indent || k == TokenKind.Dedent;

        /// <summary>The line ends and the next one is indented: a block follows.</summary>
        bool AtBlockStart => Current.kind == TokenKind.Indent ||
                             (Current.kind == TokenKind.NewLine && Peek(1).kind == TokenKind.Indent);

        void ExpectStatementEnd()
        {
            if (AtStatementEnd) return;
            Token cur = Current;
            Error(cur.span, $"Expected the end of the statement, found {Describe(cur)}");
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
            script.Span = TextSpan.Cover(first.span, Current.span);
            return script;
        }

        /// <summary>"in", "out" or "link" before a type, at a line's start: a row.</summary>
        bool IsRowStart => Current.kind == TokenKind.Identifier && Current.text is "in" or "out" or "link" && Peek(1).kind == TokenKind.Identifier;

        bool IsLinkRow => IsRowStart && Current.text == "link";

        /// <summary>link Type name: a top-level declaration whose object is set in the Inspector.</summary>
        VariableDeclaration ParseLinkRow()
        {
            Token keyword = Next(); // link
            NameToken type = ExpectTypeName();
            Token name = type != null ? ExpectName() : null;
            if (name == null) { SkipRestOfStatement(); return null; }
            if (Current.kind == TokenKind.Assign)
            {
                Error(Current.span, "A link row has no value: its object is set in the Inspector");
                SkipRestOfStatement();
            }
            return new VariableDeclaration
            {
                TypeName = type,
                Name = new(name.text, name.span),
                IsRef = true,
                Span = From(keyword),
            };
        }

        /// <summary>in Type name = literal, or out Type name = value. Returns null when the row is too broken to use.</summary>
        HeaderRow ParseHeaderRow()
        {
            Token keyword = Next(); // in / out
            var row = new HeaderRow { IsOutput = keyword.text == "out" };
            NameToken type = ExpectTypeName();
            if (type == null) { SkipRestOfStatement(); return null; }
            if (Current.kind == TokenKind.Assign || IsStatementEnd(Current.kind))
            {
                // "out result = 5": the keyword only goes on the line that declares the row.
                Error(TextSpan.Cover(keyword.span, type.Span), $"'{keyword.text}' only goes on the line that declares the row, with its type: {keyword.text} Type {type.Text}. Other lines use the name alone");
                SkipRestOfStatement();
                return null;
            }
            Token name = ExpectName();
            if (name == null) { SkipRestOfStatement(); return null; }
            row.TypeName = type;
            row.Name = new(name.text, name.span);

            if (Match(TokenKind.Assign))
                row.Default = ParseInitializer();
            row.Span = From(keyword);
            return row;
        }

        NameToken ExpectTypeName()
        {
            if (Current.kind == TokenKind.Identifier) return ParseTypeName();
            ReportExpected("a type name");
            return null;
        }

        /// <summary>int, or list&lt;int&gt; / map&lt;string, list&lt;int&gt;&gt;. The text is written in one form: "map&lt;string, int&gt;".</summary>
        NameToken ParseTypeName()
        {
            Token name = Next();
            if (Current.kind != TokenKind.Less) return new(name.text, name.span);
            Next();
            var args = new List<NameToken>();
            do
            {
                NameToken arg = ExpectTypeName();
                if (arg == null) return new(name.text, From(name));
                args.Add(arg);
            } while (Match(TokenKind.Comma));
            Expect(TokenKind.Greater, "'>'");
            var text = new System.Text.StringBuilder(name.text).Append('<');
            for (int i = 0; i < args.Count; i++) text.Append(i > 0 ? ", " : "").Append(args[i].Text);
            return new(text.Append('>').ToString(), From(name), args.ToArray());
        }

        /// <summary>The index after a type name that starts at <paramref name="i"/> (see <see cref="ParseTypeName"/>), or -1.</summary>
        int TypeEnd(int i, int depth = 0)
        {
            if (depth > 16 || Peek(i - _pos).kind != TokenKind.Identifier) return -1;
            if (Peek(i + 1 - _pos).kind != TokenKind.Less) return i + 1;
            i += 2;
            while (true)
            {
                i = TypeEnd(i, depth + 1);
                if (i < 0) return -1;
                TokenKind k = Peek(i - _pos).kind;
                if (k == TokenKind.Greater) return i + 1;
                if (k != TokenKind.Comma) return -1;
                i++;
            }
        }

        Token ExpectName()
        {
            Token t = Current;
            if (t.kind == TokenKind.Identifier) return Next();
            if (IsKeywordToken(t.kind))
            {
                Error(t.span, $"'{t.text}' is a keyword and can't be used as a name");
                return Next();
            }
            ReportExpected("a name");
            return null;
        }

        static bool IsKeywordToken(TokenKind k) =>
            k == TokenKind.If || k == TokenKind.Else || k == TokenKind.While || k == TokenKind.For ||
            k == TokenKind.Fork || k == TokenKind.Loop || k == TokenKind.Stop || k == TokenKind.Return || k == TokenKind.Invoke ||
            k == TokenKind.Break || k == TokenKind.Continue || k == TokenKind.Wait || k == TokenKind.Alloc || k == TokenKind.Reuse || k == TokenKind.Log ||
            k == TokenKind.True || k == TokenKind.False;

        // ---- Statements ---------------------------------------------------------------------

        Statement ParseStatement()
        {
            if (!EnterDepth()) return new ErrorStatement { Span = Current.span };
            int savedStart = _statementStart;
            _statementStart = _pos;
            try
            {
                Token first = Current;
                if (IsRowStart)
                {
                    Error(first.span, "in, out and link rows can't be inside a block: write them with no indentation");
                    if (IsLinkRow) ParseLinkRow();
                    else ParseHeaderRow();
                    return new ErrorStatement { Span = From(first) };
                }
                switch (first.kind)
                {
                    case TokenKind.If: return ParseIf();
                    case TokenKind.While: return ParseWhile();
                    case TokenKind.Loop: return ParseLoop();
                    case TokenKind.Stop: return ParseStop();
                    case TokenKind.For: return ParseFor();
                    case TokenKind.Return: return new ReturnStatement { Span = Next().span };
                    case TokenKind.Invoke: return new InvokeStatement { Span = Next().span };
                    case TokenKind.Log:
                    {
                        Next();
                        Expression value = ParseValue();
                        return new LogStatement { Value = value, Span = From(first) };
                    }
                    case TokenKind.Break: return new BreakStatement { Span = Next().span };
                    case TokenKind.Continue: return new ContinueStatement { Span = Next().span };
                    case TokenKind.Else:
                        Error(first.span, "'else' without a matching 'if'");
                        Next();
                        if (Current.kind == TokenKind.If) ParseIf();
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
            k == TokenKind.StarAssign || k == TokenKind.SlashAssign || k == TokenKind.CaretAssign;

        /// <summary>A declaration, an assignment, a call or a fork.</summary>
        Statement ParseSimpleStatement(bool allowDeclaration)
        {
            Token first = Current;
            TokenKind next = Peek(1).kind;

            int typeEnd = TypeEnd(_pos) - _pos;
            TokenKind afterType = typeEnd > 0 ? Peek(typeEnd).kind : TokenKind.EndOfFile;
            bool isDeclaration = typeEnd > 0 &&
                (afterType == TokenKind.Identifier ||
                 (IsKeywordToken(afterType) && (Peek(typeEnd + 1).kind == TokenKind.Assign || IsStatementEnd(Peek(typeEnd + 1).kind))));
            if (isDeclaration)
            {
                if (!allowDeclaration) Error(first.span, "A declaration is not allowed here");
                return ParseDeclaration();
            }

            if (first.kind == TokenKind.Identifier && IsAssignmentOperator(next))
                return ParseAssignment();

            if (first.kind == TokenKind.Identifier && (next == TokenKind.PlusPlus || next == TokenKind.MinusMinus))
                return ParseIncrement();

            if ((first.kind == TokenKind.PlusPlus || first.kind == TokenKind.MinusMinus) && next == TokenKind.Identifier)
            {
                // ++x: read it as x++ so the rest checks normally.
                Token op = Next();
                Token name = Next();
                Error(op.span, $"'{op.text}' goes after the variable: write {name.text}{op.text}");
                return Increment(new(name.text, name.span), op);
            }

            if (first.kind == TokenKind.Fork)
            {
                Expression fork = ParseFork();
                return new ExpressionStatement { Expression = fork, Span = From(first) };
            }

            Expression e = ParseExpression();
            if (e is VectorExpression targets && Current.kind == TokenKind.Assign)
                return ParseTupleAssignment(targets);
            if ((e is MemberExpression || e is IndexExpression) && (IsAssignmentOperator(Current.kind) || Current.kind == TokenKind.PlusPlus || Current.kind == TokenKind.MinusMinus))
                return ParseMemberAssignment(e);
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
            Token type = Current;
            NameToken typeName = ParseTypeName();
            Token name = ExpectName();
            var decl = new VariableDeclaration
            {
                TypeName = typeName,
                Name = new(name.text, name.span),
            };
            if (Match(TokenKind.Assign))
            {
                decl.Initializer = ParseInitializer();
            }
            else if (IsAssignmentOperator(Current.kind))
            {
                // "int o += g": the variable keeps its value between runs, so it can be worked on as it is declared.
                Token op = Next();
                var a = new Assignment
                {
                    Target = decl.Name,
                    OperatorSpan = op.span,
                    Operator = ToAssignmentOperator(op.kind),
                };
                a.Value = ParseInitializer();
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
                Target = new(target.text, target.span),
                OperatorSpan = op.span,
            };
            a.Operator = ToAssignmentOperator(op.kind);
            a.Value = ParseInitializer();
            a.Span = From(target);
            return a;
        }

        /// <summary>(a, b) = F(…): each part of the parentheses is a variable, a property or an item it is stored into.</summary>
        Statement ParseTupleAssignment(VectorExpression targets)
        {
            Token op = Next();
            var t = new TupleAssignment { OperatorSpan = op.span, Count = targets.Elements.Count };
            for (int i = 0; i < targets.Elements.Count; i++)
            {
                Expression target = targets.Elements[i];
                var a = new Assignment { Operator = AssignmentOperator.Assign, OperatorSpan = op.span, Span = target.Span };
                switch (target)
                {
                    case NameExpression n:
                        a.Target = n.Name;
                        break;
                    case MemberExpression m:
                        a.Target = m.Name;
                        a.Object = m.Object;
                        break;
                    case IndexExpression ix:
                        a.Target = new("[]", ix.Index.Span);
                        a.Object = ix.Object;
                        a.Index = ix.Index;
                        break;
                    default:
                        Error(target.Span, "Only a variable, a property or an item can take a value here: (a, b) = F(…)");
                        continue;
                }
                a.Value = new TupleItemExpression { Index = i, Span = target.Span };
                t.Targets.Add(a);
            }
            t.Value = ParseExpression();
            t.Span = TextSpan.Cover(targets.Span, Previous.span);
            return t;
        }

        /// <summary>v.x = 1, v.x += 1, v.x++, list[i] = 1, map[k] += 1</summary>
        Statement ParseMemberAssignment(Expression target)
        {
            Token op = Next();
            NameToken name = target is MemberExpression m ? m.Name : new("[]", ((IndexExpression)target).Index.Span);
            Assignment a;
            if (op.kind == TokenKind.PlusPlus || op.kind == TokenKind.MinusMinus)
                a = Increment(name, op);
            else
            {
                a = new Assignment { Target = name, OperatorSpan = op.span, Operator = ToAssignmentOperator(op.kind) };
                a.Value = ParseInitializer();
            }
            if (target is IndexExpression ix)
            {
                a.Object = ix.Object;
                a.Index = ix.Index;
            }
            else a.Object = ((MemberExpression)target).Object;
            a.Span = TextSpan.Cover(target.Span, Previous.span);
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
                case TokenKind.CaretAssign: return AssignmentOperator.Power;
                default: return AssignmentOperator.Assign;
            }
        }

        /// <summary>x++ or x--: a statement on its own, like an assignment.</summary>
        Statement ParseIncrement()
        {
            Token target = Next();
            Token op = Next();
            return Increment(new(target.text, target.span), op);
        }

        Assignment Increment(NameToken target, Token op)
        {
            return new Assignment
            {
                Target = target,
                Operator = op.kind == TokenKind.PlusPlus ? AssignmentOperator.Increment : AssignmentOperator.Decrement,
                OperatorSpan = op.span,
                // The implied 1, placed right after the operator.
                Value = new LiteralExpression
                {
                    Kind = LiteralKind.Int,
                    Value = 1,
                    Span = new(op.span.End, 0, op.span.Line, op.span.Column + op.span.Length),
                },
                Span = TextSpan.Cover(target.Span, op.span),
            };
        }

        /// <summary>The value after '=': an expression or a fork.</summary>
        Expression ParseInitializer()
        {
            Token t = Current;
            if (t.kind == TokenKind.Fork) return ParseFork();
            return ParseValue();
        }

        /// <summary>
        /// The forked code is the indented block under 'fork'. Only a loop or a single wait may follow
        /// 'fork' on its line: "fork loop" / "fork while (…)" / "fork for (…)" forks the loop and its block,
        /// "task t = fork wait seconds 5" forks only the wait (the task's progress is the wait's).
        /// </summary>
        Expression ParseFork()
        {
            Token fork = Next();
            if (AtBlockStart)
            {
                Block body = ParseBlock();
                return new ForkExpression { Body = body, Span = From(fork) };
            }
            if (Current.kind is TokenKind.Loop or TokenKind.While or TokenKind.For)
            {
                Statement loop = Current.kind switch
                {
                    TokenKind.Loop => ParseLoop(),
                    TokenKind.While => ParseWhile(),
                    _ => ParseFor(),
                };
                var body = new Block { Span = loop.Span };
                body.Statements.Add(loop);
                return new ForkExpression { Body = body, Span = From(fork) };
            }
            if (!AtStatementEnd)
            {
                Expression first = ParseExpression();
                var body = new Block();
                var result = new ForkExpression { Body = body, Wait = first is CallExpression { IsWait: true } w ? w : null };
                if (result.Wait != null)
                    body.Statements.Add(new ExpressionStatement { Expression = first, Span = first.Span });
                else if (!(first is ErrorExpression))
                    Error(first.Span, "Only a loop or a single wait can follow 'fork' on its line, for example: task t = fork wait seconds 2. Put other code in an indented block under it");
                if (!AtStatementEnd && result.Wait != null) Error(Current.span, "Nothing more can follow the wait of 'fork' on its line");
                SkipRestOfStatement();
                if (AtBlockStart)
                {
                    if (result.Wait != null)
                        Error(From(fork), "'fork wait …' is a single line: for more, write 'fork' alone and make the wait the first line of its block");
                    body.Statements.AddRange(ParseBlock().Statements);
                }
                body.Span = From(fork);
                result.Span = From(fork);
                return result;
            }
            Error(MissingSpan(), "'fork' needs an indented block under it");
            return new ErrorExpression { Span = fork.span };
        }

        
        /// <summary>
        /// Statements up to the end of the block (a Dedent) or of the script. An indented line that
        /// no 'if', 'while', 'loop', 'for' or 'fork' opened is reported, and its statements are kept.
        /// </summary>
        void ParseStatements(List<Statement> statements, bool inBlock)
        {
            SkipSeparators();
            while (Current.kind != TokenKind.EndOfFile)
            {
                int start = _pos;
                if (Current.kind == TokenKind.Dedent)
                {
                    if (inBlock) return;
                    Next(); // can't happen: the lexer balances Indent and Dedent
                    SkipSeparators();
                    continue;
                }
                if (Current.kind == TokenKind.Indent)
                {
                    if (_pos == 0 || Previous.kind != TokenKind.Indent) // one error for a line two or more tabs deeper
                        Error(Current.span, "Unexpected indentation: a block under 'if', 'else', 'while', 'loop', 'for' or 'fork' is one tab deeper, and so is a line that goes on with the statement above");
                    statements.AddRange(ParseIndentedBlock().Statements);
                    SkipSeparators();
                    continue;
                }
                if (!inBlock && IsLinkRow)
                {
                    Statement s = ParseLinkRow();
                    if (s != null) statements.Add(s);
                }
                else if (!inBlock && IsRowStart)
                {
                    // An in / out row: any top-level line, in any place among the code lines.
                    _statementStart = _pos;
                    HeaderRow row = ParseHeaderRow();
                    if (row != null)
                    {
                        _script.Header.Add(row);
                        // An out row's value may be computed (checked and run at the row's line).
                        if (row.IsOutput && row.Default != null && !TypeChecker.IsLiteral(row.Default))
                        {
                            row.Computed = row.Default;
                            row.Default = null;
                        }
                        // The row's line is also a statement: its value is given where it stands.
                        row.Statement = new()
	                        { Row = row, Span = row.Span };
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

        /// <summary>The body of 'if', 'else', 'while', 'loop', 'for' or 'fork': the indented lines under it.</summary>
        Block ParseBlock()
        {
            if (AtBlockStart)
            {
                if (Current.kind == TokenKind.NewLine) Next();
                return ParseIndentedBlock();
            }
            var block = new Block();
            Token at = Current;
            ReportExpected("an indented block on the next line");
            // Recovery: treat a statement on the same line as the body.
            if (!AtStatementEnd && Current.kind != TokenKind.Else)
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
                block.Span = open.span;
                return block;
            }
            try
            {
                Next(); // Indent
                ParseStatements(block.Statements, true);
                // A line holding only ';' is no statement: a block needs at least one (Csaba, 2026-12-17).
                if (block.Statements.Count == 0)
                    Error(open.span, "A block can't be empty: write at least one statement under the line that opens it");
                block.Span = block.Statements.Count > 0
                    ? TextSpan.Cover(open.span, block.Statements[block.Statements.Count - 1].Span)
                    : open.span;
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
            if (Current.kind == TokenKind.OpenParen)
            {
                Next();
                Expression c = ParseExpression();
                Expect(TokenKind.CloseParen, "')'");
                return c;
            }
            ReportExpected($"'(' after '{keyword}'");
            if (AtStatementEnd)
                return new ErrorExpression { Span = Current.span };
            return ParseExpression();
        }

        Statement ParseIf()
        {
            Token first = Current;
            var stmt = new IfStatement();
            Token kw = Next();
            stmt.Branches.Add(new()
	            { KeywordSpan = kw.span, Condition = ParseCondition("if"), Body = ParseBranchBody() });

            while (true)
            {
                int save = _pos;
                SkipNewLines();
                if (Current.kind != TokenKind.Else)
                {
                    _pos = save;
                    break;
                }
                Token elseTok = Next();
                if (Current.kind == TokenKind.If)
                {
                    Token ifTok = Next();
                    stmt.Branches.Add(new()
                    {
                        KeywordSpan = TextSpan.Cover(elseTok.span, ifTok.span),
                        Condition = ParseCondition("if"),
                        Body = ParseBranchBody(),
                    });
                    continue;
                }
                stmt.Else = ParseBranchBody();
                break;
            }
            stmt.Span = From(first);
            return stmt;
        }

        /// <summary>
        /// A branch of if / else if / else: an indented block, or on the same line one of 'break',
        /// 'continue' or 'return' (if (done) break). No other statement can follow on the line.
        /// </summary>
        Block ParseBranchBody()
        {
            TokenKind k = Current.kind;
            if (!AtStatementEnd && (k == TokenKind.Break || k == TokenKind.Continue || k == TokenKind.Return))
            {
                Statement s = ParseStatement();
                return new Block { Statements = { s }, Span = s.Span };
            }
            if (!AtBlockStart && !AtStatementEnd && k != TokenKind.Else)
            {
                Token at = Current;
                Error(at.span, "Only 'break', 'continue' or 'return' can follow on the line of 'if' or 'else': put other code in an indented block under it");
                var block = new Block();
                Statement s = ParseStatement();
                if (s != null) block.Statements.Add(s);
                block.Span = From(at);
                return block;
            }
            return ParseBlock();
        }

        Statement ParseWhile()
        {
            Token first = Next();
            var stmt = new WhileStatement { Condition = ParseCondition("while") };
            stmt.Body = ParseBlock();
            stmt.Span = From(first);
            return stmt;
        }

        /// <summary>'loop' and an indented block: while (true).</summary>
        Statement ParseLoop()
        {
            Token first = Next();
            var stmt = new WhileStatement
            {
                Condition = new LiteralExpression { Kind = LiteralKind.Bool, Value = true, Span = first.span },
                Body = ParseBlock(),
            };
            stmt.Span = From(first);
            return stmt;
        }

        /// <summary>'stop fork' (the fork block it is in) or 'stop a, b, c' (those tasks).</summary>
        Statement ParseStop()
        {
            Token first = Next();
            var stmt = new StopStatement();
            if (Match(TokenKind.Fork)) stmt.IsFork = true;
            else if (AtStatementEnd) Error(MissingSpan(), "'stop' needs the tasks to stop (stop a, b) or 'fork' (stop fork: the fork block it is in)");
            else
                do stmt.Tasks.Add(ParseExpression());
                while (Match(TokenKind.Comma));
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

            if (IsForIn())
            {
                ParseForIn(stmt);
                stmt.Body = ParseBlock();
                stmt.Span = From(first);
                return stmt;
            }

            if (Current.kind != TokenKind.Semicolon && Current.kind != TokenKind.CloseParen)
                stmt.Initializer = ParseSimpleStatement(true);
            if (Expect(TokenKind.Semicolon, "';' after the loop's start") == null) SkipForPart();

            if (Current.kind != TokenKind.Semicolon && Current.kind != TokenKind.CloseParen)
                stmt.Condition = ParseExpression();
            if (Expect(TokenKind.Semicolon, "';' after the loop's condition") == null) SkipForPart();

            if (Current.kind != TokenKind.CloseParen && !IsStatementEnd(Current.kind))
                stmt.Step = ParseSimpleStatement(false);
            if (Expect(TokenKind.CloseParen, "')'") == null) SkipUntilBlock();

            stmt.Body = ParseBlock();
            stmt.Span = From(first);
            return stmt;
        }

        /// <summary>for (T x in …), for (pair&lt;K k, V v&gt; p in …) or for (K k, V v in …)</summary>
        bool IsForIn()
        {
            int end = TypeEnd(_pos);
            if (end < 0) end = NamedPairEnd(_pos);
            if (end < 0 || Peek(end - _pos).kind != TokenKind.Identifier) return false;
            Token after = Peek(end + 1 - _pos);
            return after.kind == TokenKind.Comma || (after.kind == TokenKind.Identifier && after.text == "in");
        }

        /// <summary>The index after pair&lt;K k, V v&gt; (each name optional) that starts at <paramref name="i"/>, or -1.</summary>
        int NamedPairEnd(int i)
        {
            if (Peek(i - _pos).text != "pair" || Peek(i + 1 - _pos).kind != TokenKind.Less) return -1;
            i += 2;
            for (int part = 0; part < 2; part++)
            {
                i = TypeEnd(i);
                if (i < 0) return -1;
                if (Peek(i - _pos).kind == TokenKind.Identifier) i++;
                if (Peek(i - _pos).kind != (part == 0 ? TokenKind.Comma : TokenKind.Greater)) return -1;
                i++;
            }
            return i;
        }

        void ParseForIn(ForStatement stmt)
        {
            var item = ParseLoopVariable(stmt);
            stmt.Initializer = item;
            if (Match(TokenKind.Comma) && Current.kind == TokenKind.Identifier)
            {
                // for (K k, V v in map): one hidden pair<K, V> variable, k and v name its parts.
                VariableDeclaration value = ParseLoopVariable(stmt);
                TextSpan span = TextSpan.Cover(item.Span, value.Span);
                stmt.KeyName = item.Name;
                stmt.ValueName = value.Name;
                item.TypeName = new($"pair<{item.TypeName.Text}, {value.TypeName.Text}>", span, [item.TypeName, value.TypeName]);
                item.Name = new($"({item.Name.Text}, {value.Name.Text})", span);
                item.Span = span;
            }
            if (Current.kind == TokenKind.Identifier && Current.text == "in") Next();
            else ReportExpected("'in'");
            stmt.Collection = ParseExpression();
            if (Expect(TokenKind.CloseParen, "')'") == null) SkipUntilBlock();
        }

        VariableDeclaration ParseLoopVariable(ForStatement loop)
        {
            Token start = Current;
            NameToken type = NamedPairEnd(_pos) > TypeEnd(_pos) ? ParseNamedPair(loop) : ParseTypeName();
            Token name = ExpectName() ?? start;
            return new VariableDeclaration { TypeName = type, Name = new(name.text, name.span), Span = From(start) };
        }

        /// <summary>pair&lt;K k, V v&gt;: the type pair&lt;K, V&gt;, and k and v as the loop's names for its parts.</summary>
        NameToken ParseNamedPair(ForStatement loop)
        {
            Token start = Next();
            Next();
            var args = new NameToken[2];
            for (int part = 0; part < 2; part++)
            {
                args[part] = ParseTypeName();
                if (Current.kind == TokenKind.Identifier)
                {
                    Token name = Next();
                    if (part == 0) loop.KeyName = new(name.text, name.span);
                    else loop.ValueName = new(name.text, name.span);
                }
                Next(); // the ',' or the '>', checked by NamedPairEnd
            }
            return new($"pair<{args[0].Text}, {args[1].Text}>", From(start), args);
        }

        void SkipForPart()
        {
            while (Current.kind != TokenKind.Semicolon && Current.kind != TokenKind.CloseParen && !AtStatementEnd)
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
            if (Current.kind is TokenKind.Alloc or TokenKind.Reuse) return ParseAlloc();
            if (!EnterDepth()) return new ErrorExpression { Span = Current.span };
            try
            {
                return ParseConditional();
            }
            finally
            {
                _depth--;
            }
        }

        /// <summary>"alloc e" / "reuse e": the mark covers all of e.</summary>
        Expression ParseAlloc()
        {
            Token mark = Next();
            Expression e = ParseExpression();
            if (e.Alloc != AllocKind.None) Error(mark.span, "'alloc' or 'reuse' is written once, before the whole value");
            e.Alloc = mark.kind == TokenKind.Alloc ? AllocKind.Alloc : AllocKind.Reuse;
            e.AllocSpan = mark.span;
            return e;
        }

        Expression ParseConditional()
        {
            Expression condition = ParseBinary(1);
            if (Current.kind != TokenKind.Question) return condition;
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
                case TokenKind.Caret: op = BinaryOperator.Power; return 7;
                default: op = default; return 0;
            }
        }

        /// <summary>Precedence climbing: every operator is left-associative but '^'.</summary>
        Expression ParseBinary(int minPrecedence)
        {
            Expression left = ParseUnary();
            while (true)
            {
                int prec = Precedence(Current.kind, out BinaryOperator op);
                if (prec == 0 || prec < minPrecedence) return left;
                Token opTok = Next();
                Expression right = ParseBinary(op == BinaryOperator.Power ? prec : prec + 1);
                var b = new BinaryExpression
                {
                    Operator = op,
                    OperatorSpan = opTok.span,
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
            if (t.kind is TokenKind.Alloc or TokenKind.Reuse) return ParseAlloc();
            if (t.kind == TokenKind.Wait) return ParseWait();
            bool cast = IsCast();
            if (!cast && t.kind != TokenKind.Bang && t.kind != TokenKind.Minus) return ParseMembers(ParsePrimary());
            if (!EnterDepth()) return new ErrorExpression { Span = t.span };
            try
            {
                Next();
                if (cast)
                {
                    Token typeName = Next();
                    Token close = Next();
                    Expression castOperand = ParseUnary();
                    var c = new UnaryExpression
                    {
                        Operator = UnaryOperator.Cast,
                        CastTypeName = new(typeName.text, typeName.span),
                        OperatorSpan = TextSpan.Cover(t.span, close.span),
                        Operand = castOperand,
                        Span = TextSpan.Cover(t.span, castOperand.Span),
                    };
                    return CheckHeight(WithHeight(c, castOperand));
                }
                Expression operand = ParseUnary();
                // Fold "-literal" so that header defaults like -1 stay literals.
                if (t.kind == TokenKind.Minus && operand is LiteralExpression lit && t.span.End == operand.Span.Start)
                {
                    if (lit.Kind == LiteralKind.Int) { lit.Value = -(int)lit.Value; lit.Span = TextSpan.Cover(t.span, lit.Span); return lit; }
                    if (lit.Kind == LiteralKind.Float) { lit.Value = -(float)lit.Value; lit.Span = TextSpan.Cover(t.span, lit.Span); return lit; }
                }
                var u = new UnaryExpression
                {
                    Operator = t.kind == TokenKind.Bang ? UnaryOperator.Not : UnaryOperator.Negate,
                    OperatorSpan = t.span,
                    Operand = operand,
                    Span = TextSpan.Cover(t.span, operand.Span),
                };
                return CheckHeight(WithHeight(u, operand));
            }
            finally
            {
                _depth--;
            }
        }

        /// <summary>(TypeName) followed by the start of an operand: a cast, which binds like unary minus.</summary>
        bool IsCast()
        {
            if (Current.kind != TokenKind.OpenParen || Peek(1).kind != TokenKind.Identifier || Peek(2).kind != TokenKind.CloseParen) return false;
            if (_schema.FindType(Peek(1).text) == null) return false;
            switch (Peek(3).kind)
            {
                case TokenKind.Identifier:
                case TokenKind.IntLiteral:
                case TokenKind.FloatLiteral:
                case TokenKind.StringLiteral:
                case TokenKind.True:
                case TokenKind.False:
                case TokenKind.OpenParen:
                case TokenKind.Minus:
                case TokenKind.Bang:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Words that are keywords only in a wait: seconds, until, all, any, change.</summary>
        public static bool IsWaitForm(string word) => word is "seconds" or "until" or "all" or "any" or "change";

        /// <summary>The intrinsic of "wait until change all …" / "wait until change any …" (and "wait until change x").</summary>
        public const string changeAll = "change all", changeAny = "change any";

        /// <summary>The current word is the keyword <paramref name="word"/>: what follows it starts a value, so it isn't a name.</summary>
        bool AtFormWord(string word) =>
            Current.kind == TokenKind.Identifier && Current.text == word && Peek(1).kind is TokenKind.Identifier or TokenKind.IntLiteral or
                TokenKind.FloatLiteral or TokenKind.StringLiteral or TokenKind.True or TokenKind.False or TokenKind.OpenParen or
                TokenKind.OpenBracket or TokenKind.Bang or TokenKind.Minus;

        /// <summary>
        /// The forms of 'wait', each a call named by its keyword. Time: "wait seconds t" (t any float expression). Tasks: "wait t", "wait all a, b", "wait any a, b"
        /// (a bare "wait t" is "all" of one task). Conditions: "wait until c", "wait until all a, b" (a &amp; b),
        /// "wait until any a, b" (a | b). Changes: "wait until change x", "wait until change all a, b",
        /// "wait until change any a, b". Several values need all or any. Or "wait F(…)" for a function that waits.
        /// </summary>
        Expression ParseWait()
        {
            Token wait = Next();
            CallExpression call;
            if (AtFormWord("seconds"))
                call = WaitList("seconds", Next(), "a number of seconds", false);
            else if (Current.kind == TokenKind.Identifier && Current.text == "until")
            {
                Token until = Next();
                if (AtFormWord("change"))
                {
                    Token change = Next();
                    bool any = AtFormWord("any");
                    if (any || AtFormWord("all"))
                        call = WaitList(any ? changeAny : changeAll, Next(), "an object", true);
                    else
                        call = WaitList(changeAny, change, "an object", false);
                }
                else if (AtFormWord("all") || AtFormWord("any"))
                {
                    Token form = Next();
                    CallExpression list = WaitList("until", form, "a condition", true);
                    call = new CallExpression { Name = new(until.text, until.span), Span = list.Span };
                    if (list.Arguments.Count > 0)
                    {
                        Expression condition = list.Arguments[0];
                        for (int i = 1; i < list.Arguments.Count; i++)
                        {
                            Expression right = list.Arguments[i];
                            condition = WithHeight(new BinaryExpression
                            {
                                Operator = form.text == "all" ? BinaryOperator.And : BinaryOperator.Or,
                                OperatorSpan = form.span,
                                Left = condition,
                                Right = right,
                                Span = TextSpan.Cover(condition.Span, right.Span),
                            }, condition, right);
                        }
                        call.Arguments.Add(condition);
                    }
                }
                else
                    call = WaitList("until", until, "a condition", false);
            }
            else if (AtFormWord("all") || AtFormWord("any"))
            {
                Token form = Next();
                call = WaitList(form.text, form, "a task", true);
            }
            else
            {
                Expression e = ParseMembers(ParsePrimary());
                call = e as CallExpression;
                if (call == null)
                {
                    if (e is ErrorExpression) return new ErrorExpression { Span = From(wait) };
                    // wait t: the call has no keyword of its own, so its name is empty where the task starts.
                    call = new CallExpression { Name = new("all", new(e.Span.Start, 0, e.Span.Line, e.Span.Column)) };
                    call.Arguments.Add(e);
                    if (Current.kind == TokenKind.Comma) SeveralNeedAllOrAny("wait", "tasks");
                    call.Span = e.Span;
                    WithHeight(call, e);
                }
            }
            call.IsWait = true;
            call.Span = TextSpan.Cover(wait.span, call.Span);
            return CheckHeight(call);
        }

        /// <summary>The values after a wait keyword, as a call named <paramref name="name"/>: a list after all / any, otherwise one.</summary>
        CallExpression WaitList(string name, Token keyword, string what, bool several)
        {
            var call = new CallExpression { Name = new(name, keyword.span) };
            if (AtStatementEnd || Current.kind == TokenKind.CloseParen)
                ReportExpected(what);
            else if (several)
                do call.Arguments.Add(ParseExpression()); while (Match(TokenKind.Comma));
            else
            {
                call.Arguments.Add(ParseExpression());
                if (Current.kind == TokenKind.Comma && keyword.text == "seconds")
                {
                    Error(Current.span, "wait seconds takes one number, for example: wait seconds 2");
                    SkipRestOfStatement();
                }
                else if (Current.kind == TokenKind.Comma)
                    SeveralNeedAllOrAny(keyword.text == "change" ? "wait until change" : "wait until", keyword.text == "change" ? "objects" : "conditions");
            }
            call.Span = From(keyword);
            WithHeight(call, call.Arguments.ToArray());
            return call;
        }

        void SeveralNeedAllOrAny(string form, string what)
        {
            Error(Current.span, $"Several {what}: write {form} all … or {form} any …");
            SkipRestOfStatement();
        }

        Expression ParsePrimary()
        {
            Token t = Current;
            switch (t.kind)
            {
                case TokenKind.IntLiteral:
                    Next();
                    return new LiteralExpression { Kind = LiteralKind.Int, Value = t.value, Span = t.span };
                case TokenKind.FloatLiteral:
                    Next();
                    return new LiteralExpression { Kind = LiteralKind.Float, Value = t.value, Span = t.span };
                case TokenKind.StringLiteral:
                    Next();
                    return new LiteralExpression { Kind = LiteralKind.String, Value = t.value, Span = t.span };
                case TokenKind.True:
                case TokenKind.False:
                    Next();
                    return new LiteralExpression { Kind = LiteralKind.Bool, Value = t.kind == TokenKind.True, Span = t.span };

                case TokenKind.Identifier:
                    Next();
                    if (Current.kind == TokenKind.OpenParen) return ParseCallArguments(t);
                    if (Current.kind == TokenKind.PlusPlus || Current.kind == TokenKind.MinusMinus)
                    {
                        Token op = Next();
                        Error(op.span, $"'{t.text}{op.text}' must be a statement on its own line: it has no value");
                    }
                    return new NameExpression { Name = new(t.text, t.span), Span = t.span };

                case TokenKind.OpenParen:
                    return ParseParenthesized();

                case TokenKind.OpenBracket:
                    return ParseCollection();

                case TokenKind.Fork:
                    Error(t.span, "'fork' must start a statement or be the whole value of an assignment");
                    ParseFork();
                    return new ErrorExpression { Span = From(t) };

                default:
                    ReportExpected("a value");
                    if (!AtStatementEnd && t.kind != TokenKind.CloseParen && t.kind != TokenKind.Comma &&
                        t.kind != TokenKind.Colon)
                        Next();
                    return new ErrorExpression { Span = t.span };
            }
        }

        /// <summary>
        /// An expression or a pair literal key: value (an initializer, an assigned value, an argument, or inside ( )).
        /// The colon binds loosest, after ?: has taken its own.
        /// </summary>
        Expression ParseValue()
        {
            Expression key = ParseExpression();
            if (Current.kind != TokenKind.Colon) return key;
            Next();
            Expression value = ParseExpression();
            var pair = new PairExpression { Key = key, Value = value, Span = TextSpan.Cover(key.Span, value.Span) };
            return CheckHeight(WithHeight(pair, key, value));
        }

        /// <summary>v.x, v.Method(…) and list[i], chained.</summary>
        Expression ParseMembers(Expression e)
        {
            while (Current.kind == TokenKind.Dot || (Current.kind == TokenKind.OpenBracket && !Current.PrecededByNewLine))
            {
                if (Next().kind == TokenKind.OpenBracket)
                {
                    Expression index = ParseExpression();
                    Expect(TokenKind.CloseBracket, "']'");
                    var ix = new IndexExpression { Object = e, Index = index, Span = TextSpan.Cover(e.Span, Previous.span) };
                    e = CheckHeight(WithHeight(ix, e, index));
                    continue;
                }
                Token name = ExpectName();
                if (name == null) return new ErrorExpression { Span = TextSpan.Cover(e.Span, Previous.span) };
                if (Current.kind == TokenKind.OpenParen)
                {
                    e = ParseCallArguments(name, e);
                    continue;
                }
                var m = new MemberExpression { Object = e, Name = new(name.text, name.span), Span = TextSpan.Cover(e.Span, name.span) };
                e = CheckHeight(WithHeight(m, e));
            }
            return e;
        }

        Expression ParseCallArguments(Token name, Expression obj = null)
        {
            var call = new CallExpression { Name = new(name.text, name.span), IsMethod = obj != null };
            if (obj != null) call.Arguments.Add(obj);
            Next(); // (
            if (Current.kind != TokenKind.CloseParen)
            {
                do
                {
                    call.Arguments.Add(ParseValue());
                } while (Match(TokenKind.Comma));
            }
            Expect(TokenKind.CloseParen, "')'");
            call.Span = obj != null ? TextSpan.Cover(obj.Span, Previous.span) : From(name);
            return CheckHeight(WithHeight(call, call.Arguments.ToArray()));
        }

        /// <summary>[a, b, c], ["k": v, …] or [].</summary>
        Expression ParseCollection()
        {
            Token open = Next();
            var c = new CollectionExpression();
            if (Current.kind != TokenKind.CloseBracket)
            {
                do
                {
                    Expression item = ParseExpression();
                    if (Current.kind == TokenKind.Colon || c.Keys != null)
                    {
                        if (c.Keys == null)
                        {
                            if (c.Elements.Count > 0) Error(Current.span, "A list or set literal can't have 'key: value' items");
                            c.Keys = new();
                            foreach (Expression earlier in c.Elements) c.Keys.Add(new ErrorExpression { Span = earlier.Span });
                        }
                        c.Keys.Add(item);
                        if (Expect(TokenKind.Colon, "':' and the value of this key") == null) item = new ErrorExpression { Span = item.Span };
                        else item = ParseExpression();
                    }
                    c.Elements.Add(item);
                } while (Match(TokenKind.Comma));
            }
            Expect(TokenKind.CloseBracket, "']'");
            c.Span = From(open);
            var children = new List<Node>(c.Elements);
            if (c.Keys != null) children.AddRange(c.Keys);
            return CheckHeight(WithHeight(c, children.ToArray()));
        }

        /// <summary>( expression ) or a vector literal (a, b) / (a, b, c).</summary>
        Expression ParseParenthesized()
        {
            Token open = Next();
            if (Current.kind == TokenKind.CloseParen)
            {
                Next();
                Error(From(open), "Empty '( )' has no value");
                return new ErrorExpression { Span = From(open) };
            }
            Expression first = ParseValue();
            if (Current.kind != TokenKind.Comma)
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
