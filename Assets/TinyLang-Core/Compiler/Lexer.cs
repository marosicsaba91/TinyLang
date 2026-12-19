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
        Loop,
        Stop,
        Break,
        Continue,
        Return,
        Invoke,
        Wait,
        Alloc,
        Reuse,
        Log,
        True,
        False,

        OpenParen,
        CloseParen,
        OpenBracket,
        CloseBracket,
        Comma,
        Semicolon,
        Question,
        Colon,
        Dot,

        Plus,
        Minus,
        PlusPlus,       // ++
        MinusMinus,     // --
        Star,
        Slash,
        Percent,
        Caret,          // ^ (power)
        Bang,
        And,            // & (&& is read as & and reported)
        Or,             // | (|| is read as | and reported)

        Assign,         // =
        PlusAssign,     // +=
        MinusAssign,    // -=
        StarAssign,     // *=
        SlashAssign,    // /=
        CaretAssign,    // ^=

        Equal,          // ==
        NotEqual,       // !=
        Less,
        LessEqual,
        Greater,
        GreaterEqual,
    }

    public sealed class Token(TokenKind kind, string text, TextSpan span, object value = null)
    {
        public readonly TokenKind kind = kind;
        public readonly string text = text;
        public readonly TextSpan span = span;
        /// <summary>int, float or string for literals, otherwise null.</summary>
        public readonly object value = value;
        /// <summary>The token is the first on its line. Inside ( ) no NewLine token is emitted, so the parser uses this to end a statement whose ')' is missing.</summary>
        public bool PrecededByNewLine { get; internal set; }

        public override string ToString() => $"{kind} '{text}' @{span}";
    }

    /// <summary>
    /// Turns source text into tokens. Never throws: bad characters, bad numbers and unterminated
    /// strings are reported and skipped.
    ///
    /// Statements are separated by new lines, so the lexer emits <see cref="TokenKind.NewLine"/>
    /// tokens, but not inside ( ) or [ ]: an argument list may span several lines.
    ///
    /// Blocks are indented with tabs, one tab per level (like Python, but tabs only). At the start of
    /// each line that holds code, the lexer compares its tabs with the current level and emits one
    /// <see cref="TokenKind.Indent"/> or <see cref="TokenKind.Dedent"/> per level of difference, right
    /// after the line's NewLine. Blank and comment-only lines don't change the level. A space at the
    /// start of a line (before its first non-blank character) is an error. Inside ( ) or [ ] the
    /// tabs of a continuation line don't count.
    ///
    /// Comments are // to the end of the line, or /* */ (nesting, may span lines). A block comment
    /// is whitespace: the code after its '*/' continues the line where the comment started.
    ///
    /// A statement goes on over the next lines when they are indented exactly one tab deeper than its
    /// first line (Csaba, 2026-12-09), all at that one level: no NewLine or Indent between them. Under
    /// a line that opens a block (if, else, while, for, loop, or one with fork) a deeper line is the
    /// block. A line that opens a block must fit on one line (Csaba, 2026-12-18): continuing its open
    /// ( or [ is an error (still read as a continuation, for recovery). Elsewhere, inside an open ( or [, a
    /// line one tab deeper continues the brackets when
    /// the line before ends with a comma, an operator or an open bracket, or the line starts with a
    /// closing bracket or an operator. Brackets don't free the indentation: a line of them at another
    /// depth is an error. A bracket the next line doesn't continue is taken as unclosed and the line
    /// is read as new code, so a missing ')' can't swallow the rest of the script.
    /// </summary>
    public sealed class Lexer
    {
        static readonly Dictionary<string, TokenKind> _keywords = new()
        {
            { "if", TokenKind.If },
            { "else", TokenKind.Else },
            { "while", TokenKind.While },
            { "for", TokenKind.For },
            { "fork", TokenKind.Fork },
            { "loop", TokenKind.Loop },
            { "stop", TokenKind.Stop },
            { "break", TokenKind.Break },
            { "continue", TokenKind.Continue },
            { "return", TokenKind.Return },
            { "invoke", TokenKind.Invoke },
            { "wait", TokenKind.Wait },
            { "alloc", TokenKind.Alloc },
            { "reuse", TokenKind.Reuse },
            { "log", TokenKind.Log },
            { "true", TokenKind.True },
            { "false", TokenKind.False },
        };

        public static bool IsKeyword(string word) => _keywords.ContainsKey(word);

        readonly string _text;
        readonly DiagnosticBag _diagnostics;
        readonly List<Token> _tokens = new();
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

        // The statement being read opens a block: it starts with if / else / while / for / loop / fork, or has a fork.
        bool _header;

        void Add(Token t)
        {
            if (t.kind != TokenKind.NewLine && t.kind != TokenKind.Indent && t.kind != TokenKind.Dedent)
            {
                TokenKind last = LastKind;
                if (last == TokenKind.NewLine || last == TokenKind.Indent || last == TokenKind.Dedent ||
                    (last == TokenKind.Semicolon && _groupDepth == 0 && t.kind != TokenKind.CloseParen && t.kind != TokenKind.CloseBracket))
                    _header = false;
                bool first = last is TokenKind.NewLine or TokenKind.Indent or TokenKind.Dedent;
                if (t.kind == TokenKind.Fork || (first && t.kind is TokenKind.If or TokenKind.Else or TokenKind.While or TokenKind.For or TokenKind.Loop))
                    _header = true;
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
            Lexer lexer = new(text, diagnostics);
            lexer.Run();
            return lexer._tokens;
        }

        char Current => _pos < _text.Length ? _text[_pos] : '\0';
        char Peek(int offset) => _pos + offset < _text.Length ? _text[_pos + offset] : '\0';

        TextSpan SpanFrom(int start, int line, int column) => new(start, _pos - start, line, column);

        TokenKind LastKind => _tokens.Count > 0 ? _tokens[^1].kind : TokenKind.NewLine;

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

                if (c is '\n' or '\r')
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
                    TokenKind kind = _keywords.TryGetValue(word, out TokenKind kw) ? kw : TokenKind.Identifier;
                    Add(new Token(kind, word, SpanFrom(start, line, column)));
                    continue;
                }

                if (IsDigit(c) || (c == '.' && IsDigit(Peek(1))))
                {
                    LexNumber(start, line, column);
                    continue;
                }

                if (c == '"')
                {
                    LexString(start, line, column);
                    continue;
                }

                if (c is '{' or '}')
                {
                    _pos++;
                    _diagnostics.Error(SpanFrom(start, line, column),
                        $"'{c}' is not used in TinyLang: a block is the lines under 'if', 'while', 'loop', 'for' or 'fork', indented one more tab");
                    continue;
                }

                TokenKind? op = LexOperator(c);
                if (op.HasValue)
                {
                    TokenKind k = op.Value;
                    if (k is TokenKind.OpenParen or TokenKind.OpenBracket) _groupDepth++;
                    else if (k is TokenKind.CloseParen or TokenKind.CloseBracket && _groupDepth > 0) _groupDepth--;
                    string text = _text.Substring(start, _pos - start);
                    // TinyLang's & and | are already lazy, like C#'s && and ||: one form only (Csaba 2026-12-12).
                    if (text is "&&" or "||")
                        _diagnostics.Error(SpanFrom(start, line, column), $"Write '{text[0]}' instead of '{text}': TinyLang's '{text[0]}' is already lazy (the right side runs only when needed)");
                    Add(new Token(k, text, SpanFrom(start, line, column)));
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
            if (first is '\0' or '\n' or '\r') return; // blank line

            if (space)
                _diagnostics.Error(new TextSpan(_pos, i - _pos, _line, 1),
                    "A line can't start with spaces: indent with tabs");

            // Block comments before the code are whitespace: the code after them is this line's.
            while (first == '/' && i + 1 < _text.Length && _text[i + 1] == '*')
            {
                int end = BlockCommentEnd(_text, i);
                i = end < 0 ? _text.Length : end;
                while (i < _text.Length && (_text[i] == ' ' || _text[i] == '\t')) i++;
                first = i < _text.Length ? _text[i] : '\0';
            }
            if (first is '\0' or '\n' or '\r') return; // comment-only line
            if (first == '/' && i + 1 < _text.Length && _text[i + 1] == '/') return; // comment-only line

            bool deeper = _tokens.Count > 0 && LastKind != TokenKind.NewLine && tabs == _indent + 1;
            if (_groupDepth > 0)
            {
                if (ContinuesBrackets(first))
                {
                    // A line that opens a block is one line (Csaba, 2026-12-18): a wrapped one sits at its body's depth.
                    if (_header)
                        _diagnostics.Error(new TextSpan(_pos, i - _pos, _line, 1),
                            "A line that opens a block (if, else, while, for, loop, fork) must fit on one line");
                    else if (tabs != _indent + 1)
                        _diagnostics.Error(new TextSpan(_pos, i - _pos, _line, 1),
                            "A statement goes on over lines indented exactly one tab deeper than its first line");
                    _hasBreak = false;
                    return;
                }
                if (deeper && !_header)
                {
                    _hasBreak = false;
                    return;
                }
                _groupDepth = 0; // an unclosed '(' or '[': this line is code again
            }
            else if (deeper && !_header)
            {
                // Goes on with the statement above: no NewLine, and its first token is no line start for the parser.
                _hasBreak = false;
                _sawNewLine = false;
                return;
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
            if (")],+-*/%^&|=<>?:;".IndexOf(first) >= 0) return true;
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
                case TokenKind.Caret:
                case TokenKind.Bang:
                case TokenKind.And:
                case TokenKind.Or:
                case TokenKind.Assign:
                case TokenKind.PlusAssign:
                case TokenKind.MinusAssign:
                case TokenKind.StarAssign:
                case TokenKind.SlashAssign:
                case TokenKind.CaretAssign:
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
                if (c is ' ' or '\t' or '\f' or '\v' or '﻿')
                {
                    _pos++;
                }
                else if (c == '/' && Peek(1) == '/')
                {
                    while (_pos < _text.Length && Current != '\n' && Current != '\r') _pos++;
                }
                else if (c == '/' && Peek(1) == '*')
                {
                    int end = BlockCommentEnd(_text, _pos);
                    if (end < 0)
                    {
                        _diagnostics.Error(new TextSpan(_pos, 2, _line, _pos - _lineStart + 1), "Unclosed comment: missing '*/'");
                        end = _text.Length;
                    }
                    while (_pos < end)
                    {
                        if (Current is '\n' or '\r') ConsumeNewLine();
                        else _pos++;
                    }
                }
                else break;
            }
        }

        /// <summary>Just after the '*/' that closes the block comment at <paramref name="start"/> (comments nest), or -1 when it is never closed.</summary>
        public static int BlockCommentEnd(string text, int start)
        {
            int depth = 0;
            int i = start;
            while (i + 1 < text.Length)
            {
                if (text[i] == '/' && text[i + 1] == '*') { depth++; i += 2; }
                else if (text[i] == '*' && text[i + 1] == '/') { i += 2; if (--depth == 0) return i; }
                else i++;
            }
            return -1;
        }

        static bool IsIdentStart(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '_';
        static bool IsIdentPart(char c) => IsIdentStart(c) || IsDigit(c);
        static bool IsDigit(char c) => c is >= '0' and <= '9';

        /// <summary>12, 1.5, .5 (Csaba, 2026-12-19), 2f; but not 1. (a digit must follow the point).</summary>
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
            if (Current is 'f' or 'F')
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

        /// <summary>
        /// A string may span lines (Csaba, 2026-12-09): the line break is in the text as '\n'. Each next line is
        /// indented exactly one tab deeper than the statement, like any line that goes on with it, and those tabs
        /// are not in the text (\t puts one in it). It goes on over a line
        /// break only when an odd number of quotes follows (its closing one, then whole strings): so a string missing
        /// its '"' is only its line, and doesn't swallow the rest of the script up to the next string's quote.
        /// </summary>
        void LexString(int start, int line, int column)
        {
            _pos++; // opening quote
            StringBuilder sb = new();
            while (true)
            {
                char c = Current;
                if (_pos >= _text.Length || (c is '\n' or '\r' && !StringCloses(_pos)))
                {
                    _diagnostics.Error(new TextSpan(start, 1, line, column), "Unterminated string: missing closing '\"'");
                    break;
                }
                if (c is '\n' or '\r')
                {
                    ConsumeNewLine();
                    sb.Append('\n');
                    int tabs = 0;
                    bool space = false;
                    while (Current is '\t' or ' ')
                    {
                        if (Current == '\t') tabs++;
                        else space = true;
                        _pos++;
                    }
                    if (space || tabs != _indent + 1)
                        _diagnostics.Error(new TextSpan(_lineStart, _pos - _lineStart, _line, 1),
                            "A string goes on over lines indented exactly one tab deeper than its statement's first line");
                    continue;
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
                                $"Unknown escape sequence '\\{(e is '\0' or '\n' or '\r' ? "" : Printable(e))}'");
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

        /// <summary>Inside a string at a line break at <paramref name="i"/>: is an odd number of quotes after it (so one closes this string)?</summary>
        bool StringCloses(int i)
        {
            bool odd = false;
            for (; i < _text.Length; i++)
            {
                if (_text[i] == '\\') i++;
                else if (_text[i] == '"') odd = !odd;
            }
            return odd;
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
                case '.': _pos++; return TokenKind.Dot;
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
                case '^':
                    if (n == '=') { _pos += 2; return TokenKind.CaretAssign; }
                    _pos++; return TokenKind.Caret;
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
