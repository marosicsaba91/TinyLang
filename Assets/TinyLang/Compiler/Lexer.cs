using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Tiny.Compiler
{
    public enum TokenKind
    {
        EndOfFile,
        NewLine,
        Indent,         // the line is one tab deeper than the one before: a block starts
        Dedent,         // one block ends (one token per level)
        Identifier,
        IntLiteral,
        FloatLiteral,
        StringLiteral,

        // Keywords (matched as whole words only)
        If,
        Else,
        While,
        For,
        Fork,
        Return,
        True,
        False,

        Ref,         // @Ref

        OpenParen,
        CloseParen,
        OpenBracket,
        CloseBracket,
        Comma,
        Semicolon,
        Question,
        Colon,

        Plus,
        Minus,
        PlusPlus,       // ++
        MinusMinus,     // --
        Star,
        Slash,
        Percent,
        Bang,
        And,            // & or &&
        Or,             // | or ||

        Assign,         // =
        PlusAssign,     // +=
        MinusAssign,    // -=
        StarAssign,     // *=
        SlashAssign,    // /=

        Equal,          // ==
        NotEqual,       // !=
        Less,
        LessEqual,
        Greater,
        GreaterEqual,
    }

    public sealed class Token
    {
        public readonly TokenKind Kind;
        public readonly string Text;
        public readonly TextSpan Span;
        /// <summary>int, float or string for literals, otherwise null.</summary>
        public readonly object Value;
        /// <summary>The token is the first on its line. Inside ( ) no NewLine token is emitted, so the parser uses this to end a statement whose ')' is missing.</summary>
        public bool PrecededByNewLine { get; internal set; }

        public Token(TokenKind kind, string text, TextSpan span, object value = null)
        {
            Kind = kind;
            Text = text;
            Span = span;
            Value = value;
        }

        public override string ToString() => $"{Kind} '{Text}' @{Span}";
    }

    /// <summary>
    /// Turns source text into tokens. Never throws: bad characters, bad numbers and unterminated
    /// strings are reported and skipped.
    ///
    /// Statements are separated by new lines, so the lexer emits <see cref="TokenKind.NewLine"/>
    /// tokens, but not inside ( ) or [ ]: an argument list or a for header may span several lines.
    ///
    /// Blocks are indented with tabs, one tab per level (like Python, but tabs only). At the start of
    /// each line that holds code, the lexer compares its tabs with the current level and emits one
    /// <see cref="TokenKind.Indent"/> or <see cref="TokenKind.Dedent"/> per level of difference, right
    /// after the line's NewLine. Blank and comment-only lines don't change the level. A space at the
    /// start of a line (before its first non-blank character) is an error. Inside ( ) or [ ] the
    /// tabs of a continuation line don't count.
    ///
    /// A line inside ( ) or [ ] continues the brackets only when the line before ends with a
    /// comma, an operator or an open bracket, or the line starts with a closing bracket or an
    /// operator. Otherwise the bracket is taken as unclosed and the line is read as new code, so a
    /// missing ')' can't swallow the rest of the script.
    /// </summary>
    public sealed class Lexer
    {
        static readonly Dictionary<string, TokenKind> Keywords = new Dictionary<string, TokenKind>
        {
            { "if", TokenKind.If },
            { "else", TokenKind.Else },
            { "while", TokenKind.While },
            { "for", TokenKind.For },
            { "fork", TokenKind.Fork },
            { "return", TokenKind.Return },
            { "true", TokenKind.True },
            { "false", TokenKind.False },
        };

        public static bool IsKeyword(string word) => Keywords.ContainsKey(word);

        readonly string _text;
        readonly DiagnosticBag _diagnostics;
        readonly List<Token> _tokens = new List<Token>();
        int _pos;
        int _line = 1;
        int _lineStart;
        int _groupDepth;
        bool _sawNewLine;
        bool _atLineStart = true;
        int _indent;
        // Where the line break after the last token is: the NewLine and Dedent tokens are placed there.
        TextSpan _breakSpan;
        bool _hasBreak;

        void Add(Token t)
        {
            if (t.Kind != TokenKind.NewLine && t.Kind != TokenKind.Indent && t.Kind != TokenKind.Dedent)
            {
                t.PrecededByNewLine = _sawNewLine;
                _sawNewLine = false;
            }
            _tokens.Add(t);
        }

        Lexer(string text, DiagnosticBag diagnostics)
        {
            _text = text ?? "";
            _diagnostics = diagnostics;
        }

        public static List<Token> Tokenize(string text, DiagnosticBag diagnostics)
        {
            var lexer = new Lexer(text, diagnostics);
            lexer.Run();
            return lexer._tokens;
        }

        char Current => _pos < _text.Length ? _text[_pos] : '\0';
        char Peek(int offset) => _pos + offset < _text.Length ? _text[_pos + offset] : '\0';

        TextSpan SpanFrom(int start, int line, int column) => new TextSpan(start, _pos - start, line, column);

        TokenKind LastKind => _tokens.Count > 0 ? _tokens[_tokens.Count - 1].Kind : TokenKind.NewLine;

        void Run()
        {
            if (Current == '\uFEFF') _pos++;
            while (true)
            {
                if (_atLineStart)
                {
                    _atLineStart = false;
                    StartLine();
                }
                SkipWhitespaceAndComments();
                if (_pos >= _text.Length) break;

                int start = _pos;
                int line = _line;
                int column = _pos - _lineStart + 1;
                char c = Current;

                if (c == '\n' || c == '\r')
                {
                    if (!_hasBreak && _tokens.Count > 0 && LastKind != TokenKind.NewLine)
                    {
                        _breakSpan = new TextSpan(start, 0, line, column);
                        _hasBreak = true;
                    }
                    ConsumeNewLine();
                    _sawNewLine = true;
                    _atLineStart = true;
                    continue;
                }

                if (IsIdentStart(c))
                {
                    while (IsIdentPart(Current)) _pos++;
                    string word = _text.Substring(start, _pos - start);
                    TokenKind kind = Keywords.TryGetValue(word, out TokenKind kw) ? kw : TokenKind.Identifier;
                    Add(new Token(kind, word, SpanFrom(start, line, column)));
                    continue;
                }

                if (IsDigit(c))
                {
                    LexNumber(start, line, column);
                    continue;
                }

                if (c == '"')
                {
                    LexString(start, line, column);
                    continue;
                }

                if (c == '@')
                {
                    _pos++;
                    while (IsIdentPart(Current)) _pos++;
                    string word = _text.Substring(start, _pos - start);
                    TextSpan span = SpanFrom(start, line, column);
                    if (word == "@Ref")
                        Add(new Token(TokenKind.Ref, word, span));
                    else if (word == "@")
                        _diagnostics.Error(span, "'@' must be followed by Ref (@Ref)");
                    else
                    {
                        // Report it, but keep an @Ref token so the rest of the line parses normally.
                        _diagnostics.Error(span, $"Unknown directive '{word}'. Only @Ref exists");
                        Add(new Token(TokenKind.Ref, word, span));
                    }
                    continue;
                }

                if (c == '{' || c == '}')
                {
                    _pos++;
                    _diagnostics.Error(SpanFrom(start, line, column),
                        $"'{c}' is not used in TinyLang: a block is the lines under 'if', 'while', 'for' or 'fork', indented one more tab");
                    continue;
                }

                TokenKind? op = LexOperator(c);
                if (op.HasValue)
                {
                    TokenKind k = op.Value;
                    if (k == TokenKind.OpenParen || k == TokenKind.OpenBracket) _groupDepth++;
                    else if ((k == TokenKind.CloseParen || k == TokenKind.CloseBracket) && _groupDepth > 0) _groupDepth--;
                    Add(new Token(k, _text.Substring(start, _pos - start), SpanFrom(start, line, column)));
                    continue;
                }

                _pos++;
                _diagnostics.Error(SpanFrom(start, line, column), $"Unexpected character '{Printable(c)}'");
            }

            // Close the open blocks: the last line ends, then one Dedent per level.
            if (_indent > 0)
            {
                TextSpan end = _hasBreak ? _breakSpan : new TextSpan(_pos, 0, _line, _pos - _lineStart + 1);
                if (LastKind != TokenKind.NewLine) Add(new Token(TokenKind.NewLine, "\\n", end));
                for (; _indent > 0; _indent--) Add(new Token(TokenKind.Dedent, "", end));
            }
            Add(new Token(TokenKind.EndOfFile, "", new TextSpan(_pos, 0, _line, _pos - _lineStart + 1)));
        }

        /// <summary>
        /// At the first character of a line: checks its indentation, and on a line with code (not
        /// blank, not only a comment, not a continuation inside brackets) emits the NewLine that ends
        /// the previous line and the Indent / Dedent tokens that move to this line's level.
        /// </summary>
        void StartLine()
        {
            int i = _pos;
            int tabs = 0;
            int spaces = 0;
            while (i < _text.Length && (_text[i] == '\t' || _text[i] == ' ' || _text[i] == '\f' || _text[i] == '\v'))
            {
                if (_text[i] == '\t') tabs++;
                else spaces++;
                i++;
            }
            bool space = spaces > 0;
            // After the error, read four spaces as a tab (rounded) so the blocks still parse.
            if (space) tabs += (spaces + 2) / 4;
            char first = i < _text.Length ? _text[i] : '\0';
            if (first == '\0' || first == '\n' || first == '\r') return; // blank line

            if (space)
                _diagnostics.Error(new TextSpan(_pos, i - _pos, _line, 1),
                    "A line can't start with spaces: indent with tabs");

            if (first == '/' && i + 1 < _text.Length && _text[i + 1] == '/') return; // comment-only line

            if (_groupDepth > 0)
            {
                if (ContinuesBrackets(first))
                {
                    _hasBreak = false;
                    return;
                }
                _groupDepth = 0; // an unclosed '(' or '[': this line is code again
            }

            if (_tokens.Count > 0 && LastKind != TokenKind.NewLine)
                Add(new Token(TokenKind.NewLine, "\\n", _hasBreak ? _breakSpan : new TextSpan(_pos, 0, _line, 1)));
            TextSpan dedentSpan = _hasBreak ? _breakSpan : new TextSpan(_pos, 0, _line, 1);
            _hasBreak = false;

            for (; _indent < tabs; _indent++)
                Add(new Token(TokenKind.Indent, "\t", new TextSpan(_pos + _indent, 1, _line, _indent + 1)));
            for (; _indent > tabs; _indent--)
                Add(new Token(TokenKind.Dedent, "", dedentSpan));
        }

        /// <summary>Inside ( ) or [ ]: does the line starting with <paramref name="first"/> continue them?</summary>
        bool ContinuesBrackets(char first)
        {
            if (")],+-*/%&|=<>?:;".IndexOf(first) >= 0) return true;
            switch (LastKind)
            {
                case TokenKind.OpenParen:
                case TokenKind.OpenBracket:
                case TokenKind.Comma:
                case TokenKind.Semicolon:
                case TokenKind.Question:
                case TokenKind.Colon:
                case TokenKind.Plus:
                case TokenKind.Minus:
                case TokenKind.Star:
                case TokenKind.Slash:
                case TokenKind.Percent:
                case TokenKind.Bang:
                case TokenKind.And:
                case TokenKind.Or:
                case TokenKind.Assign:
                case TokenKind.PlusAssign:
                case TokenKind.MinusAssign:
                case TokenKind.StarAssign:
                case TokenKind.SlashAssign:
                case TokenKind.Equal:
                case TokenKind.NotEqual:
                case TokenKind.Less:
                case TokenKind.LessEqual:
                case TokenKind.Greater:
                case TokenKind.GreaterEqual:
                    return true;
                default:
                    return false;
            }
        }

        static string Printable(char c)
        {
            if (c < ' ' || c == 127) return "\\u" + ((int)c).ToString("X4");
            return c.ToString();
        }

        void ConsumeNewLine()
        {
            if (Current == '\r' && Peek(1) == '\n') _pos += 2;
            else _pos++;
            _line++;
            _lineStart = _pos;
        }

        void SkipWhitespaceAndComments()
        {
            while (_pos < _text.Length)
            {
                char c = Current;
                if (c == ' ' || c == '\t' || c == '\f' || c == '\v' || c == '﻿')
                {
                    _pos++;
                }
                else if (c == '/' && Peek(1) == '/')
                {
                    while (_pos < _text.Length && Current != '\n' && Current != '\r') _pos++;
                }
                else break;
            }
        }

        static bool IsIdentStart(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';
        static bool IsIdentPart(char c) => IsIdentStart(c) || IsDigit(c);
        static bool IsDigit(char c) => c >= '0' && c <= '9';

        void LexNumber(int start, int line, int column)
        {
            while (IsDigit(Current)) _pos++;
            bool isFloat = false;
            if (Current == '.' && IsDigit(Peek(1)))
            {
                isFloat = true;
                _pos++;
                while (IsDigit(Current)) _pos++;
            }
            int numberEnd = _pos;
            if (Current == 'f' || Current == 'F')
            {
                isFloat = true;
                _pos++;
            }

            // A number glued to letters (12abc) is one bad token, not a number followed by a name.
            if (IsIdentPart(Current))
            {
                while (IsIdentPart(Current)) _pos++;
                TextSpan bad = SpanFrom(start, line, column);
                _diagnostics.Error(bad, $"'{_text.Substring(start, _pos - start)}' is not a valid number");
                Add(new Token(TokenKind.IntLiteral, _text.Substring(start, _pos - start), bad, 0));
                return;
            }

            string digits = _text.Substring(start, numberEnd - start);
            string text = _text.Substring(start, _pos - start);
            TextSpan span = SpanFrom(start, line, column);
            if (isFloat)
            {
                if (!double.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double d)
                    || d > float.MaxValue)
                {
                    _diagnostics.Error(span, $"'{text}' is too large for a float");
                    d = 0;
                }
                Add(new Token(TokenKind.FloatLiteral, text, span, (float)d));
            }
            else
            {
                if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int i))
                {
                    _diagnostics.Error(span, $"'{text}' is too large for an int");
                    i = 0;
                }
                Add(new Token(TokenKind.IntLiteral, text, span, i));
            }
        }

        void LexString(int start, int line, int column)
        {
            _pos++; // opening quote
            var sb = new StringBuilder();
            while (true)
            {
                char c = Current;
                if (_pos >= _text.Length || c == '\n' || c == '\r')
                {
                    _diagnostics.Error(SpanFrom(start, line, column), "Unterminated string: missing closing '\"'");
                    break;
                }
                if (c == '"')
                {
                    _pos++;
                    break;
                }
                if (c == '\\')
                {
                    int escStart = _pos;
                    int escColumn = _pos - _lineStart + 1;
                    _pos++;
                    char e = Current;
                    switch (e)
                    {
                        case '"': sb.Append('"'); _pos++; break;
                        case '\\': sb.Append('\\'); _pos++; break;
                        case 'n': sb.Append('\n'); _pos++; break;
                        case 't': sb.Append('\t'); _pos++; break;
                        case 'r': sb.Append('\r'); _pos++; break;
                        case '0': sb.Append('\0'); _pos++; break;
                        default:
                            if (_pos < _text.Length && e != '\n' && e != '\r') _pos++;
                            _diagnostics.Error(new TextSpan(escStart, _pos - escStart, _line, escColumn),
                                $"Unknown escape sequence '\\{(e == '\0' || e == '\n' || e == '\r' ? "" : Printable(e))}'");
                            break;
                    }
                    continue;
                }
                sb.Append(c);
                _pos++;
            }
            Add(new Token(TokenKind.StringLiteral, _text.Substring(start, _pos - start),
                SpanFrom(start, line, column), sb.ToString()));
        }

        TokenKind? LexOperator(char c)
        {
            char n = Peek(1);
            switch (c)
            {
                case '(': _pos++; return TokenKind.OpenParen;
                case ')': _pos++; return TokenKind.CloseParen;
                case '[': _pos++; return TokenKind.OpenBracket;
                case ']': _pos++; return TokenKind.CloseBracket;
                case ',': _pos++; return TokenKind.Comma;
                case ';': _pos++; return TokenKind.Semicolon;
                case '?': _pos++; return TokenKind.Question;
                case ':': _pos++; return TokenKind.Colon;
                case '%': _pos++; return TokenKind.Percent;
                case '+':
                    if (n == '=') { _pos += 2; return TokenKind.PlusAssign; }
                    if (n == '+') { _pos += 2; return TokenKind.PlusPlus; }
                    _pos++; return TokenKind.Plus;
                case '-':
                    if (n == '=') { _pos += 2; return TokenKind.MinusAssign; }
                    if (n == '-') { _pos += 2; return TokenKind.MinusMinus; }
                    _pos++; return TokenKind.Minus;
                case '*':
                    if (n == '=') { _pos += 2; return TokenKind.StarAssign; }
                    _pos++; return TokenKind.Star;
                case '/':
                    if (n == '=') { _pos += 2; return TokenKind.SlashAssign; }
                    _pos++; return TokenKind.Slash;
                case '!':
                    if (n == '=') { _pos += 2; return TokenKind.NotEqual; }
                    _pos++; return TokenKind.Bang;
                case '=':
                    if (n == '=') { _pos += 2; return TokenKind.Equal; }
                    _pos++; return TokenKind.Assign;
                case '<':
                    if (n == '=') { _pos += 2; return TokenKind.LessEqual; }
                    _pos++; return TokenKind.Less;
                case '>':
                    if (n == '=') { _pos += 2; return TokenKind.GreaterEqual; }
                    _pos++; return TokenKind.Greater;
                case '&':
                    _pos += n == '&' ? 2 : 1; return TokenKind.And;
                case '|':
                    _pos += n == '|' ? 2 : 1; return TokenKind.Or;
                default:
                    return null;
            }
        }
    }
}
