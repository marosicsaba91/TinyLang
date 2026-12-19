using System.Collections.Generic;
using System.Text;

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
        public const int maxDepth = 128;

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

        static readonly LanguageSchema _builtInTypes = new();
        readonly LanguageSchema _schema;

        Parser(List<Token> tokens, DiagnosticBag diagnostics, LanguageSchema schema)
        {
            _tokens = tokens;
            _diagnostics = diagnostics;
            _schema = schema ?? _builtInTypes;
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
                return new TextSpan(prev.span.End, 0, prev.span.Line, prev.span.Column + prev.span.Length);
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
            if (_depth >= maxDepth)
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

        /// <summary>Line breaks between statements. A ';' is an error (Csaba, 2026-12-19): only a for header has them.</summary>
        void SkipSeparators()
        {
            while (Current.kind is TokenKind.NewLine or TokenKind.Semicolon)
            {
                Token t = Next();
                if (t.kind == TokenKind.Semicolon) Error(t.span, "A statement ends with its line: remove the ';' (only a for header has them)");
            }
        }

        void SkipNewLines()
        {
            while (Current.kind == TokenKind.NewLine) Next();
        }

        bool AtStatementEnd => IsStatementEnd(Current.kind) || (Current.PrecededByNewLine && _pos > _statementStart);

        static bool IsStatementEnd(TokenKind k) =>
            k is TokenKind.NewLine or TokenKind.Semicolon or TokenKind.EndOfFile or TokenKind.Indent or TokenKind.Dedent;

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
                if (c != null && c.height > h) h = c.height;
            node.height = h + 1;
            return node;
        }

        Expression CheckHeight(Expression e)
        {
            if (e.height <= maxDepth) return e;
            if (!_tooDeep)
            {
                Error(e.span, "This expression is too complex");
                _tooDeep = true;
            }
            return new ErrorExpression { span = e.span };
        }

        // ---- Script and header --------------------------------------------------------------

        Script ParseScript()
        {
            Script script = new();
            _script = script;
            Token first = Current;
            ParseStatements(script.statements, false);
            script.span = TextSpan.Cover(first.span, Current.span);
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
                typeName = type,
                name = new NameToken(name.text, name.span),
                isRef = true,
                span = From(keyword),
            };
        }

        /// <summary>in Type name = literal, or out Type name = value. Returns null when the row is too broken to use.</summary>
        HeaderRow ParseHeaderRow()
        {
            Token keyword = Next(); // in / out
            HeaderRow row = new() { isOutput = keyword.text == "out" };
            NameToken type = ExpectTypeName();
            if (type == null) { SkipRestOfStatement(); return null; }
            if (Current.kind == TokenKind.Assign || IsStatementEnd(Current.kind))
            {
                // "out result = 5": the keyword only goes on the line that declares the row.
                Error(TextSpan.Cover(keyword.span, type.span), $"'{keyword.text}' only goes on the line that declares the row, with its type: {keyword.text} Type {type.text}. Other lines use the name alone");
                SkipRestOfStatement();
                return null;
            }
            Token name = ExpectName();
            if (name == null) { SkipRestOfStatement(); return null; }
            row.typeName = type;
            row.name = new NameToken(name.text, name.span);

            if (Match(TokenKind.Assign))
                row.@default = ParseInitializer();
            row.span = From(keyword);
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
            if (Current.kind != TokenKind.Less) return new NameToken(name.text, name.span);
            Next();
            List<NameToken> args = new();
            do
            {
                NameToken arg = ExpectTypeName();
                if (arg == null) return new NameToken(name.text, From(name));
                args.Add(arg);
            } while (Match(TokenKind.Comma));
            Expect(TokenKind.Greater, "'>'");
            StringBuilder text = new StringBuilder(name.text).Append('<');
            for (int i = 0; i < args.Count; i++) text.Append(i > 0 ? ", " : "").Append(args[i].text);
            return new NameToken(text.Append('>').ToString(), From(name), args.ToArray());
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
            k is TokenKind.If or TokenKind.Else or TokenKind.While or TokenKind.For or TokenKind.Fork or TokenKind.Loop or TokenKind.Stop or TokenKind.Return or TokenKind.Invoke or TokenKind.Break or TokenKind.Continue or TokenKind.Wait or TokenKind.Alloc or TokenKind.Reuse or TokenKind.Log or TokenKind.True or TokenKind.False;

        // ---- Statements ---------------------------------------------------------------------

        Statement ParseStatement()
        {
            if (!EnterDepth()) return new ErrorStatement { span = Current.span };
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
                    return new ErrorStatement { span = From(first) };
                }
                switch (first.kind)
                {
                    case TokenKind.If: return ParseIf();
                    case TokenKind.While: return ParseWhile();
                    case TokenKind.Loop: return ParseLoop();
                    case TokenKind.Stop: return ParseStop();
                    case TokenKind.For: return ParseFor();
                    case TokenKind.Return:
                    {
                        Next();
                        Expression value = AtStatementEnd ? null : ParseValue();
                        return new ReturnStatement { value = value, span = From(first) };
                    }
                    case TokenKind.Invoke: return new InvokeStatement { span = Next().span };
                    case TokenKind.Log:
                    {
                        Next();
                        Expression value = ParseValue();
                        return new LogStatement { value = value, span = From(first) };
                    }
                    case TokenKind.Break: return new BreakStatement { span = Next().span };
                    case TokenKind.Continue: return new ContinueStatement { span = Next().span };
                    case TokenKind.Else:
                        Error(first.span, "'else' without a matching 'if'");
                        Next();
                        if (Current.kind == TokenKind.If) ParseIf();
                        else if (AtBlockStart) ParseBlock();
                        return new ErrorStatement { span = From(first) };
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
            k is TokenKind.Assign or TokenKind.PlusAssign or TokenKind.MinusAssign or TokenKind.StarAssign or TokenKind.SlashAssign or TokenKind.CaretAssign;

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

            if (first.kind == TokenKind.Identifier && next is TokenKind.PlusPlus or TokenKind.MinusMinus)
                return ParseIncrement();

            if (first.kind is TokenKind.PlusPlus or TokenKind.MinusMinus && next == TokenKind.Identifier)
            {
                // ++x: read it as x++ so the rest checks normally.
                Token op = Next();
                Token name = Next();
                Error(op.span, $"'{op.text}' goes after the variable: write {name.text}{op.text}");
                return Increment(new NameToken(name.text, name.span), op);
            }

            if (first.kind == TokenKind.Fork)
            {
                Expression fork = ParseFork();
                return new ExpressionStatement { expression = fork, span = From(first) };
            }

            Expression e = ParseExpression();
            if (e is VectorExpression targets && Current.kind == TokenKind.Assign)
                return ParseTupleAssignment(targets);
            if (e is MemberExpression or IndexExpression && (IsAssignmentOperator(Current.kind) || Current.kind == TokenKind.PlusPlus || Current.kind == TokenKind.MinusMinus))
                return ParseMemberAssignment(e);
            if (e is CallExpression or ErrorExpression)
                return new ExpressionStatement { expression = e, span = From(first) };

            if (e is BinaryExpression { @operator: BinaryOperator.Equal, left: NameExpression })
                Error(e.span, "Only declarations, assignments and calls can be statements. Did you mean '=' instead of '=='?");
            else
                Error(e.span, "Only declarations, assignments and calls can be statements");
            return new ErrorStatement { span = From(first) };
        }

        Statement ParseDeclaration()
        {
            Token type = Current;
            NameToken typeName = ParseTypeName();
            Token name = ExpectName();
            VariableDeclaration decl = new()
            {
                typeName = typeName,
                name = new NameToken(name.text, name.span),
            };
            if (Match(TokenKind.Assign))
            {
                decl.initializer = ParseInitializer();
            }
            else if (IsAssignmentOperator(Current.kind))
            {
                // "int o += g": the variable keeps its value between runs, so it can be worked on as it is declared.
                Token op = Next();
                Assignment a = new()
                {
                    target = decl.name,
                    operatorSpan = op.span,
                    @operator = ToAssignmentOperator(op.kind),
                };
                a.value = ParseInitializer();
                a.span = From(type);
                decl.compound = a;
            }
            decl.span = From(type);
            return decl;
        }

        Statement ParseAssignment()
        {
            Token target = Next();
            Token op = Next();
            Assignment a = new()
            {
                target = new NameToken(target.text, target.span),
                operatorSpan = op.span,
            };
            a.@operator = ToAssignmentOperator(op.kind);
            a.value = ParseInitializer();
            a.span = From(target);
            return a;
        }

        /// <summary>(a, b) = F(…): each part of the parentheses is a variable, a property or an item it is stored into.</summary>
        Statement ParseTupleAssignment(VectorExpression targets)
        {
            Token op = Next();
            TupleAssignment t = new() { operatorSpan = op.span, count = targets.elements.Count };
            for (int i = 0; i < targets.elements.Count; i++)
            {
                Expression target = targets.elements[i];
                Assignment a = new() { @operator = AssignmentOperator.Assign, operatorSpan = op.span, span = target.span };
                switch (target)
                {
                    case NameExpression n:
                        a.target = n.name;
                        break;
                    case MemberExpression m:
                        a.target = m.name;
                        a.@object = m.@object;
                        break;
                    case IndexExpression ix:
                        a.target = new NameToken("[]", ix.index.span);
                        a.@object = ix.@object;
                        a.index = ix.index;
                        break;
                    default:
                        Error(target.span, "Only a variable, a property or an item can take a value here: (a, b) = F(…)");
                        continue;
                }
                a.value = new TupleItemExpression { index = i, span = target.span };
                t.targets.Add(a);
            }
            t.value = ParseExpression();
            t.span = TextSpan.Cover(targets.span, Previous.span);
            return t;
        }

        /// <summary>v.x = 1, v.x += 1, v.x++, list[i] = 1, map[k] += 1</summary>
        Statement ParseMemberAssignment(Expression target)
        {
            Token op = Next();
            NameToken name = target is MemberExpression m ? m.name : new NameToken("[]", ((IndexExpression)target).index.span);
            Assignment a;
            if (op.kind is TokenKind.PlusPlus or TokenKind.MinusMinus)
                a = Increment(name, op);
            else
            {
                a = new Assignment { target = name, operatorSpan = op.span, @operator = ToAssignmentOperator(op.kind) };
                a.value = ParseInitializer();
            }
            if (target is IndexExpression ix)
            {
                a.@object = ix.@object;
                a.index = ix.index;
            }
            else a.@object = ((MemberExpression)target).@object;
            a.span = TextSpan.Cover(target.span, Previous.span);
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
            return Increment(new NameToken(target.text, target.span), op);
        }

        Assignment Increment(NameToken target, Token op)
        {
            return new Assignment
            {
                target = target,
                @operator = op.kind == TokenKind.PlusPlus ? AssignmentOperator.Increment : AssignmentOperator.Decrement,
                operatorSpan = op.span,
                // The implied 1, placed right after the operator.
                value = new LiteralExpression
                {
                    kind = LiteralKind.Int,
                    value = 1,
                    span = new TextSpan(op.span.End, 0, op.span.Line, op.span.Column + op.span.Length),
                },
                span = TextSpan.Cover(target.span, op.span),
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
                return new ForkExpression { body = body, span = From(fork) };
            }
            if (Current.kind is TokenKind.Loop or TokenKind.While or TokenKind.For)
            {
                Statement loop = Current.kind switch
                {
                    TokenKind.Loop => ParseLoop(),
                    TokenKind.While => ParseWhile(),
                    _ => ParseFor(),
                };
                Block body = new() { span = loop.span };
                body.statements.Add(loop);
                return new ForkExpression { body = body, span = From(fork) };
            }
            if (!AtStatementEnd)
            {
                Expression first = ParseExpression();
                Block body = new();
                ForkExpression result = new() { body = body, wait = first is CallExpression { isWait: true } w ? w : null };
                if (result.wait != null)
                    body.statements.Add(new ExpressionStatement { expression = first, span = first.span });
                else if (!(first is ErrorExpression))
                    Error(first.span, "Only a loop or a single wait can follow 'fork' on its line, for example: task t = fork wait seconds 2. Put other code in an indented block under it");
                if (!AtStatementEnd && result.wait != null) Error(Current.span, "Nothing more can follow the wait of 'fork' on its line");
                SkipRestOfStatement();
                if (AtBlockStart)
                {
                    if (result.wait != null)
                        Error(From(fork), "'fork wait …' is a single line: for more, write 'fork' alone and make the wait the first line of its block");
                    body.statements.AddRange(ParseBlock().statements);
                }
                body.span = From(fork);
                result.span = From(fork);
                return result;
            }
            Error(MissingSpan(), "'fork' needs an indented block under it");
            return new ErrorExpression { span = fork.span };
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
                    statements.AddRange(ParseIndentedBlock().statements);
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
                        _script.header.Add(row);
                        // An out row's value may be computed (checked and run at the row's line).
                        if (row.isOutput && row.@default != null && !TypeChecker.IsLiteral(row.@default))
                        {
                            row.computed = row.@default;
                            row.@default = null;
                        }
                        // The row's line is also a statement: its value is given where it stands.
                        row.statement = new RowStatement
	                        { row = row, span = row.span };
                        statements.Add(row.statement);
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
            Block block = new();
            Token at = Current;
            ReportExpected("an indented block on the next line");
            // Recovery: treat a statement on the same line as the body.
            if (!AtStatementEnd && Current.kind != TokenKind.Else)
            {
                Statement s = ParseStatement();
                if (s != null) block.statements.Add(s);
            }
            block.span = From(at);
            return block;
        }

        /// <summary>From an Indent to its Dedent.</summary>
        Block ParseIndentedBlock()
        {
            Block block = new();
            Token open = Current;
            if (!EnterDepth())
            {
                block.span = open.span;
                return block;
            }
            try
            {
                Next(); // Indent
                ParseStatements(block.statements, true);
                // A line holding only ';' is no statement: a block needs at least one (Csaba, 2026-12-17).
                if (block.statements.Count == 0)
                    Error(open.span, "A block can't be empty: write at least one statement under the line that opens it");
                block.span = block.statements.Count > 0
                    ? TextSpan.Cover(open.span, block.statements[block.statements.Count - 1].span)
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
                return new ErrorExpression { span = Current.span };
            return ParseExpression();
        }

        Statement ParseIf()
        {
            Token first = Current;
            IfStatement stmt = new();
            Token kw = Next();
            stmt.branches.Add(new IfBranch
	            { keywordSpan = kw.span, condition = ParseCondition("if"), body = ParseBranchBody() });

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
                    stmt.branches.Add(new IfBranch
                    {
                        keywordSpan = TextSpan.Cover(elseTok.span, ifTok.span),
                        condition = ParseCondition("if"),
                        body = ParseBranchBody(),
                    });
                    continue;
                }
                stmt.@else = ParseBranchBody();
                break;
            }
            stmt.span = From(first);
            return stmt;
        }

        /// <summary>
        /// A branch of if / else if / else: an indented block, or on the same line one of 'break',
        /// 'continue' or 'return' (if (done) break). No other statement can follow on the line.
        /// </summary>
        Block ParseBranchBody()
        {
            TokenKind k = Current.kind;
            if (!AtStatementEnd && k is TokenKind.Break or TokenKind.Continue or TokenKind.Return)
            {
                Statement s = ParseStatement();
                return new Block { statements = { s }, span = s.span };
            }
            if (!AtBlockStart && !AtStatementEnd && k != TokenKind.Else)
            {
                Token at = Current;
                Error(at.span, "Only 'break', 'continue' or 'return' can follow on the line of 'if' or 'else': put other code in an indented block under it");
                Block block = new();
                Statement s = ParseStatement();
                if (s != null) block.statements.Add(s);
                block.span = From(at);
                return block;
            }
            return ParseBlock();
        }

        Statement ParseWhile()
        {
            Token first = Next();
            WhileStatement stmt = new() { condition = ParseCondition("while") };
            stmt.body = ParseBlock();
            stmt.span = From(first);
            return stmt;
        }

        /// <summary>'loop' and an indented block: while (true).</summary>
        Statement ParseLoop()
        {
            Token first = Next();
            WhileStatement stmt = new()
            {
                condition = new LiteralExpression { kind = LiteralKind.Bool, value = true, span = first.span },
                body = ParseBlock(),
            };
            stmt.span = From(first);
            return stmt;
        }

        /// <summary>'stop fork' (the fork block it is in) or 'stop a, b, c' (those tasks).</summary>
        Statement ParseStop()
        {
            Token first = Next();
            StopStatement stmt = new();
            if (Match(TokenKind.Fork)) stmt.isFork = true;
            else if (AtStatementEnd) Error(MissingSpan(), "'stop' needs the tasks to stop (stop a, b) or 'fork' (stop fork: the fork block it is in)");
            else
                do stmt.tasks.Add(ParseExpression());
                while (Match(TokenKind.Comma));
            stmt.span = From(first);
            return stmt;
        }

        Statement ParseFor()
        {
            Token first = Next();
            ForStatement stmt = new();
            if (Expect(TokenKind.OpenParen, "'(' after 'for'") == null)
            {
                SkipUntilBlock();
                stmt.body = ParseBlock();
                stmt.span = From(first);
                return stmt;
            }

            if (IsForIn())
            {
                ParseForIn(stmt);
                stmt.body = ParseBlock();
                stmt.span = From(first);
                return stmt;
            }

            if (Current.kind != TokenKind.Semicolon && Current.kind != TokenKind.CloseParen)
                stmt.initializer = ParseSimpleStatement(true);
            if (Expect(TokenKind.Semicolon, "';' after the loop's start") == null) SkipForPart();

            if (Current.kind != TokenKind.Semicolon && Current.kind != TokenKind.CloseParen)
                stmt.condition = ParseExpression();
            if (Expect(TokenKind.Semicolon, "';' after the loop's condition") == null) SkipForPart();

            if (Current.kind != TokenKind.CloseParen && !IsStatementEnd(Current.kind))
                stmt.step = ParseSimpleStatement(false);
            if (Expect(TokenKind.CloseParen, "')'") == null) SkipUntilBlock();

            stmt.body = ParseBlock();
            stmt.span = From(first);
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
            VariableDeclaration item = ParseLoopVariable(stmt);
            stmt.initializer = item;
            if (Match(TokenKind.Comma) && Current.kind == TokenKind.Identifier)
            {
                // for (K k, V v in map): one hidden pair<K, V> variable, k and v name its parts.
                VariableDeclaration value = ParseLoopVariable(stmt);
                TextSpan span = TextSpan.Cover(item.span, value.span);
                stmt.keyName = item.name;
                stmt.valueName = value.name;
                item.typeName = new NameToken($"pair<{item.typeName.text}, {value.typeName.text}>", span, [item.typeName, value.typeName]);
                item.name = new NameToken($"({item.name.text}, {value.name.text})", span);
                item.span = span;
            }
            if (Current.kind == TokenKind.Identifier && Current.text == "in") Next();
            else ReportExpected("'in'");
            stmt.collection = ParseExpression();
            if (Expect(TokenKind.CloseParen, "')'") == null) SkipUntilBlock();
        }

        VariableDeclaration ParseLoopVariable(ForStatement loop)
        {
            Token start = Current;
            NameToken type = NamedPairEnd(_pos) > TypeEnd(_pos) ? ParseNamedPair(loop) : ParseTypeName();
            Token name = ExpectName() ?? start;
            return new VariableDeclaration { typeName = type, name = new NameToken(name.text, name.span), span = From(start) };
        }

        /// <summary>pair&lt;K k, V v&gt;: the type pair&lt;K, V&gt;, and k and v as the loop's names for its parts.</summary>
        NameToken ParseNamedPair(ForStatement loop)
        {
            Token start = Next();
            Next();
            NameToken[] args = new NameToken[2];
            for (int part = 0; part < 2; part++)
            {
                args[part] = ParseTypeName();
                if (Current.kind == TokenKind.Identifier)
                {
                    Token name = Next();
                    if (part == 0) loop.keyName = new NameToken(name.text, name.span);
                    else loop.valueName = new NameToken(name.text, name.span);
                }
                Next(); // the ',' or the '>', checked by NamedPairEnd
            }
            return new NameToken($"pair<{args[0].text}, {args[1].text}>", From(start), args);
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
            if (!EnterDepth()) return new ErrorExpression { span = Current.span };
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
            if (e.alloc != AllocKind.None) Error(mark.span, "'alloc' or 'reuse' is written once, before the whole value");
            e.alloc = mark.kind == TokenKind.Alloc ? AllocKind.Alloc : AllocKind.Reuse;
            e.allocSpan = mark.span;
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
            ConditionalExpression e = new()
            {
                condition = condition,
                whenTrue = whenTrue,
                whenFalse = whenFalse,
                span = TextSpan.Cover(condition.span, whenFalse.span),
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
                BinaryExpression b = new()
                {
                    @operator = op,
                    operatorSpan = opTok.span,
                    left = left,
                    right = right,
                    span = TextSpan.Cover(left.span, right.span),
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
            if (!EnterDepth()) return new ErrorExpression { span = t.span };
            try
            {
                Next();
                if (cast)
                {
                    Token typeName = Next();
                    Token close = Next();
                    Expression castOperand = ParseUnary();
                    UnaryExpression c = new()
                    {
                        @operator = UnaryOperator.Cast,
                        castTypeName = new NameToken(typeName.text, typeName.span),
                        operatorSpan = TextSpan.Cover(t.span, close.span),
                        operand = castOperand,
                        span = TextSpan.Cover(t.span, castOperand.span),
                    };
                    return CheckHeight(WithHeight(c, castOperand));
                }
                Expression operand = ParseUnary();
                // Fold "-literal" so that header defaults like -1 stay literals.
                if (t.kind == TokenKind.Minus && operand is LiteralExpression lit && t.span.End == operand.span.Start)
                {
                    if (lit.kind == LiteralKind.Int) { lit.value = -(int)lit.value; lit.span = TextSpan.Cover(t.span, lit.span); return lit; }
                    if (lit.kind == LiteralKind.Float) { lit.value = -(float)lit.value; lit.span = TextSpan.Cover(t.span, lit.span); return lit; }
                }
                UnaryExpression u = new()
                {
                    @operator = t.kind == TokenKind.Bang ? UnaryOperator.Not : UnaryOperator.Negate,
                    operatorSpan = t.span,
                    operand = operand,
                    span = TextSpan.Cover(t.span, operand.span),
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
                    call = new CallExpression { name = new NameToken(until.text, until.span), span = list.span };
                    if (list.arguments.Count > 0)
                    {
                        Expression condition = list.arguments[0];
                        for (int i = 1; i < list.arguments.Count; i++)
                        {
                            Expression right = list.arguments[i];
                            condition = WithHeight(new BinaryExpression
                            {
                                @operator = form.text == "all" ? BinaryOperator.And : BinaryOperator.Or,
                                operatorSpan = form.span,
                                left = condition,
                                right = right,
                                span = TextSpan.Cover(condition.span, right.span),
                            }, condition, right);
                        }
                        call.arguments.Add(condition);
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
                    if (e is ErrorExpression) return new ErrorExpression { span = From(wait) };
                    // wait t: the call has no keyword of its own, so its name is empty where the task starts.
                    call = new CallExpression { name = new NameToken("all", new TextSpan(e.span.Start, 0, e.span.Line, e.span.Column)) };
                    call.arguments.Add(e);
                    if (Current.kind == TokenKind.Comma) SeveralNeedAllOrAny("wait", "tasks");
                    call.span = e.span;
                    WithHeight(call, e);
                }
            }
            call.isWait = true;
            call.span = TextSpan.Cover(wait.span, call.span);
            return CheckHeight(call);
        }

        /// <summary>The values after a wait keyword, as a call named <paramref name="name"/>: a list after all / any, otherwise one.</summary>
        CallExpression WaitList(string name, Token keyword, string what, bool several)
        {
            CallExpression call = new() { name = new NameToken(name, keyword.span) };
            if (AtStatementEnd || Current.kind == TokenKind.CloseParen)
                ReportExpected(what);
            else if (several)
                do call.arguments.Add(ParseExpression()); while (Match(TokenKind.Comma));
            else
            {
                call.arguments.Add(ParseExpression());
                if (Current.kind == TokenKind.Comma && keyword.text == "seconds")
                {
                    Error(Current.span, "wait seconds takes one number, for example: wait seconds 2");
                    SkipRestOfStatement();
                }
                else if (Current.kind == TokenKind.Comma)
                    SeveralNeedAllOrAny(keyword.text == "change" ? "wait until change" : "wait until", keyword.text == "change" ? "objects" : "conditions");
            }
            call.span = From(keyword);
            WithHeight(call, call.arguments.ToArray());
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
                    return new LiteralExpression { kind = LiteralKind.Int, value = t.value, span = t.span };
                case TokenKind.FloatLiteral:
                    Next();
                    return new LiteralExpression { kind = LiteralKind.Float, value = t.value, span = t.span };
                case TokenKind.StringLiteral:
                    Next();
                    return new LiteralExpression { kind = LiteralKind.String, value = t.value, span = t.span };
                case TokenKind.True:
                case TokenKind.False:
                    Next();
                    return new LiteralExpression { kind = LiteralKind.Bool, value = t.kind == TokenKind.True, span = t.span };

                case TokenKind.Identifier:
                    Next();
                    if (Current.kind == TokenKind.OpenParen) return ParseCallArguments(t);
                    if (Current.kind is TokenKind.PlusPlus or TokenKind.MinusMinus)
                    {
                        Token op = Next();
                        Error(op.span, $"'{t.text}{op.text}' must be a statement on its own line: it has no value");
                    }
                    return new NameExpression { name = new NameToken(t.text, t.span), span = t.span };

                case TokenKind.OpenParen:
                    return ParseParenthesized();

                case TokenKind.OpenBracket:
                    return ParseCollection();

                case TokenKind.Dot:
                {
                    Next();
                    Token name = ExpectName();
                    if (name == null) return new ErrorExpression { span = From(t) };
                    NameExpression type = new() { name = new NameToken("", t.span), span = t.span };
                    return new MemberExpression
                    {
                        @object = type, name = new NameToken(name.text, name.span), isShorthand = true,
                        span = TextSpan.Cover(t.span, name.span),
                    };
                }

                case TokenKind.Fork:
                    Error(t.span, "'fork' must start a statement or be the whole value of an assignment");
                    ParseFork();
                    return new ErrorExpression { span = From(t) };

                default:
                    ReportExpected("a value");
                    if (!AtStatementEnd && t.kind != TokenKind.CloseParen && t.kind != TokenKind.Comma &&
                        t.kind != TokenKind.Colon)
                        Next();
                    return new ErrorExpression { span = t.span };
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
            PairExpression pair = new() { key = key, value = value, span = TextSpan.Cover(key.span, value.span) };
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
                    IndexExpression ix = new() { @object = e, index = index, span = TextSpan.Cover(e.span, Previous.span) };
                    e = CheckHeight(WithHeight(ix, e, index));
                    continue;
                }
                Token name = ExpectName();
                if (name == null) return new ErrorExpression { span = TextSpan.Cover(e.span, Previous.span) };
                if (Current.kind == TokenKind.OpenParen)
                {
                    e = ParseCallArguments(name, e);
                    continue;
                }
                MemberExpression m = new() { 
	                @object = e,
	                name = new NameToken(name.text, name.span),
	                span = TextSpan.Cover(e.span, name.span) };
                e = CheckHeight(WithHeight(m, e));
            }
            return e;
        }

        Expression ParseCallArguments(Token name, Expression obj = null)
        {
            CallExpression call = new() { name = new NameToken(name.text, name.span), isMethod = obj != null };
            if (obj != null) call.arguments.Add(obj);
            Next(); // (
            if (Current.kind != TokenKind.CloseParen)
            {
                do
                {
                    call.arguments.Add(ParseValue());
                } while (Match(TokenKind.Comma));
            }
            Expect(TokenKind.CloseParen, "')'");
            call.span = obj != null ? TextSpan.Cover(obj.span, Previous.span) : From(name);
            return CheckHeight(WithHeight(call, call.arguments.ToArray()));
        }

        /// <summary>[a, b, c], ["k": v, …] or [].</summary>
        Expression ParseCollection()
        {
            Token open = Next();
            CollectionExpression c = new();
            if (Current.kind != TokenKind.CloseBracket)
            {
                do
                {
                    Expression item = ParseExpression();
                    if (Current.kind == TokenKind.Colon || c.keys != null)
                    {
                        if (c.keys == null)
                        {
                            if (c.elements.Count > 0) Error(Current.span, "A list or set literal can't have 'key: value' items");
                            c.keys = [];
                            foreach (Expression earlier in c.elements) c.keys.Add(new ErrorExpression { span = earlier.span });
                        }
                        c.keys.Add(item);
                        if (Expect(TokenKind.Colon, "':' and the value of this key") == null) item = new ErrorExpression { span = item.span };
                        else item = ParseExpression();
                    }
                    c.elements.Add(item);
                } while (Match(TokenKind.Comma));
            }
            Expect(TokenKind.CloseBracket, "']'");
            c.span = From(open);
            List<Node> children = [.. c.elements];
            if (c.keys != null) children.AddRange(c.keys);
            return CheckHeight(WithHeight(c, [.. children]));
        }

        /// <summary>( expression ) or a vector literal (a, b) / (a, b, c).</summary>
        Expression ParseParenthesized()
        {
            Token open = Next();
            if (Current.kind == TokenKind.CloseParen)
            {
                Next();
                Error(From(open), "Empty '( )' has no value");
                return new ErrorExpression { span = From(open) };
            }
            Expression first = ParseValue();
            if (Current.kind != TokenKind.Comma)
            {
                Expect(TokenKind.CloseParen, "')'");
                return first;
            }
            VectorExpression vector = new();
            vector.elements.Add(first);
            while (Match(TokenKind.Comma))
                vector.elements.Add(ParseExpression());
            Expect(TokenKind.CloseParen, "')'");
            vector.span = From(open);
            return CheckHeight(WithHeight(vector, vector.elements.ToArray()));
        }
    }
}
