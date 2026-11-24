using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Tiny.Compiler
{
    public enum TokenKind
    {
        EndOfFile,
        NewLine,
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
        True,
        False,

        UniRef,         // @UniRef

        OpenParen,
        CloseParen,
        OpenBrace,
        CloseBrace,
        OpenBracket,
        CloseBracket,
        Comma,
        Semicolon,
        Question,
        Colon,

        Plus,
        Minus,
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
    /// A '{' or '}' resets that nesting, so one unclosed '(' can't swallow the rest of the script.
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

        void Add(Token t)
        {
            if (t.Kind != TokenKind.NewLine)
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

        void Run()
        {
            while (true)
            {
                SkipWhitespaceAndComments();
                if (_pos >= _text.Length) break;

                int start = _pos;
                int line = _line;
                int column = _pos - _lineStart + 1;
                char c = Current;

                if (c == '\n' || c == '\r')
                {
                    ConsumeNewLine();
                    if (_groupDepth == 0)
                    {
                        // One NewLine token per run of line breaks.
                        if (_tokens.Count > 0 && _tokens[_tokens.Count - 1].Kind != TokenKind.NewLine)
                            Add(new Token(TokenKind.NewLine, "\\n", new TextSpan(start, 1, line, column)));
                    }
                    _sawNewLine = true;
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
                    if (word == "@UniRef")
                        Add(new Token(TokenKind.UniRef, word, span));
                    else if (word == "@")
                        _diagnostics.Error(span, "'@' must be followed by UniRef (@UniRef)");
                    else
                    {
                        // Report it, but keep an @UniRef token so the rest of the line parses normally.
                        _diagnostics.Error(span, $"Unknown directive '{word}'. Only @UniRef exists");
                        Add(new Token(TokenKind.UniRef, word, span));
                    }
                    continue;
                }

                if ((c == '+' || c == '-') && Peek(1) == c && !_sawNewLine && _tokens.Count > 0 &&
                    (_tokens[_tokens.Count - 1].Kind == TokenKind.Identifier || _tokens[_tokens.Count - 1].Kind == TokenKind.CloseParen))
                {
                    // i++ / i--: not in the language. Report it, then read it as "i += 1" so the rest parses.
                    _pos += 2;
                    TextSpan span = SpanFrom(start, line, column);
                    _diagnostics.Error(span, $"'{c}{c}' is not supported: write {(c == '+' ? "+= 1" : "-= 1")}");
                    Add(new Token(c == '+' ? TokenKind.PlusAssign : TokenKind.MinusAssign, c + "" + c, span));
                    Add(new Token(TokenKind.IntLiteral, "1", new TextSpan(_pos, 0, line, column + 2), 1));
                    continue;
                }

                TokenKind? op = LexOperator(c);
                if (op.HasValue)
                {
                    TokenKind k = op.Value;
                    if (k == TokenKind.OpenParen || k == TokenKind.OpenBracket) _groupDepth++;
                    else if ((k == TokenKind.CloseParen || k == TokenKind.CloseBracket) && _groupDepth > 0) _groupDepth--;
                    else if (k == TokenKind.OpenBrace || k == TokenKind.CloseBrace) _groupDepth = 0;
                    Add(new Token(k, _text.Substring(start, _pos - start), SpanFrom(start, line, column)));
                    continue;
                }

                _pos++;
                _diagnostics.Error(SpanFrom(start, line, column), $"Unexpected character '{Printable(c)}'");
            }

            Add(new Token(TokenKind.EndOfFile, "", new TextSpan(_pos, 0, _line, _pos - _lineStart + 1)));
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
                case '{': _pos++; return TokenKind.OpenBrace;
                case '}': _pos++; return TokenKind.CloseBrace;
                case '[': _pos++; return TokenKind.OpenBracket;
                case ']': _pos++; return TokenKind.CloseBracket;
                case ',': _pos++; return TokenKind.Comma;
                case ';': _pos++; return TokenKind.Semicolon;
                case '?': _pos++; return TokenKind.Question;
                case ':': _pos++; return TokenKind.Colon;
                case '%': _pos++; return TokenKind.Percent;
                case '+':
                    if (n == '=') { _pos += 2; return TokenKind.PlusAssign; }
                    _pos++; return TokenKind.Plus;
                case '-':
                    if (n == '=') { _pos += 2; return TokenKind.MinusAssign; }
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
