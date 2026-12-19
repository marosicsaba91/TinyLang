using System.Collections.Generic;
using System.Text;

namespace Tiny.Compiler
{
    /// <summary>
    /// Code formatting (the editor's Format code): one space around binary operators, '=' and the conditional's
    /// '?' ':', after a comma, a for header's ';', a keyword, a cast, and before a '//'
    /// comment; a pair's ':' only gets the space after it; no space anywhere else between tokens. Indentation,
    /// strings and comment text stay as they are; trailing spaces go and runs of blank lines become one.
    /// </summary>
    public static class Formatter
    {
        public static string Format(string code)
        {
            List<Token> tokens = new();
            foreach (Token t in Lexer.Tokenize(code, new DiagnosticBag()))
                if (t.kind is not (TokenKind.NewLine or TokenKind.Indent or TokenKind.Dedent or TokenKind.EndOfFile) &&
                    t.span.Length > 0)
                    tokens.Add(t);

            StringBuilder sb = new();
            int at = 0, depth = 0;
            Token prev = null;
            bool prevUnary = false, prevGenericOpen = false;
            // '<' of list / set / map / pair, by bracket depth; and the '?' still waiting for their ':'.
            Stack<int> generics = new();
            Dictionary<int, int> questions = new();

            foreach (Token t in tokens)
            {
                bool genericOpen = t.kind == TokenKind.Less && prev is { kind: TokenKind.Identifier, text: "list" or "set" or "map" or "pair" or "state" };
                bool genericClose = t.kind == TokenKind.Greater && generics.Count > 0 && generics.Peek() == depth;
                bool pairColon = false;
                if (t.kind == TokenKind.Colon)
                {
                    questions.TryGetValue(depth, out int open);
                    if (open > 0) questions[depth] = open - 1;
                    else pairColon = true;
                }

                bool unary = t.kind == TokenKind.Bang ||
                             (t.kind is TokenKind.Minus or TokenKind.Plus && !EndsValue(prev));

                bool space = prev != null && !prevUnary && !NoSpaceAfter(prev) && !NoSpaceBefore(prev, t) &&
                             !genericOpen && !genericClose && !pairColon && !prevGenericOpen;
                Gap(sb, code, at, t.span.Start, prev != null, space);
                sb.Append(code, t.span.Start, t.span.Length);
                at = t.span.End;

                if (genericOpen) generics.Push(depth);
                else if (genericClose) generics.Pop();
                else if (t.kind is TokenKind.OpenParen or TokenKind.OpenBracket) depth++;
                else if (t.kind is TokenKind.CloseParen or TokenKind.CloseBracket) depth--;
                else if (t.kind == TokenKind.Question) questions[depth] = questions.GetValueOrDefault(depth) + 1;

                prevGenericOpen = genericOpen;
                prev = t;
                prevUnary = unary;
            }

            Gap(sb, code, at, code.Length, prev != null, false);
            return sb.ToString();
        }

        static bool EndsValue(Token t) =>
            t is { kind: TokenKind.Identifier or TokenKind.IntLiteral or TokenKind.FloatLiteral or
	            TokenKind.StringLiteral or TokenKind.True or TokenKind.False or TokenKind.CloseParen or
	            TokenKind.CloseBracket
            };

        static bool NoSpaceAfter(Token t) => t.kind is TokenKind.OpenParen or TokenKind.OpenBracket or TokenKind.Dot;

        static bool NoSpaceBefore(Token prev, Token t) => t.kind switch
        {
            TokenKind.CloseParen or TokenKind.CloseBracket or TokenKind.Comma or TokenKind.Semicolon or
                TokenKind.PlusPlus or TokenKind.MinusMinus => true,
            // v.x, but == .Fire
            TokenKind.Dot => EndsValue(prev),
            // A call, and an index.
            TokenKind.OpenParen or TokenKind.OpenBracket => prev.kind is TokenKind.Identifier or TokenKind.CloseParen or
                TokenKind.CloseBracket,
            _ => false,
        };

        /// <summary>
        /// Writes code[from, to), the text between two tokens. Whitespace on one line becomes one space or nothing;
        /// a comment keeps its text with one space before it; at a line break the trailing spaces go, the next
        /// line's indentation stays, and blank lines in a row become one. A gap holding anything else (a character
        /// the lexer skipped) stays as it is.
        /// </summary>
        static void Gap(StringBuilder sb, string code, int from, int to, bool afterToken, bool space)
        {
            if (from >= to)
            {
                if (space) sb.Append(' ');
                return;
            }

            List<(int start, int end, bool comment)> parts = new();
            int i = from;
            while (i < to)
            {
                char c = code[i];
                if (c == '/' && i + 1 < to && code[i + 1] == '/')
                {
                    int end = code.IndexOf('\n', i);
                    if (end < 0 || end > to) end = to;
                    parts.Add((i, end, true));
                    i = end;
                }
                else if (c == '/' && i + 1 < to && code[i + 1] == '*')
                {
                    int level = 0, j = i;
                    while (j < to)
                    {
                        if (code[j] == '/' && j + 1 < to && code[j + 1] == '*') { level++; j += 2; }
                        else if (code[j] == '*' && j + 1 < to && code[j + 1] == '/')
                        {
                            j += 2;
                            if (--level == 0) break;
                        }
                        else j++;
                    }

                    parts.Add((i, j, true));
                    i = j;
                }
                else if (c is ' ' or '\t' or '\r' or '\n')
                {
                    int j = i;
                    while (j < to && code[j] is ' ' or '\t' or '\r' or '\n') j++;
                    parts.Add((i, j, false));
                    i = j;
                }
                else
                {
                    sb.Append(code, from, to - from);
                    return;
                }
            }

            for (int p = 0; p < parts.Count; p++)
            {
                (int start, int end, bool comment) = parts[p];
                if (comment)
                {
                    sb.Append(code, start, end - start);
                    continue;
                }

                string ws = code.Substring(start, end - start);
                int lastBreak = ws.LastIndexOf('\n');
                bool atStart = p == 0 && !afterToken;
                if (lastBreak < 0)
                {
                    // Spaces on one line: before a comment or between tokens.
                    bool last = p == parts.Count - 1;
                    if (atStart) sb.Append(ws);
                    else if (last ? space : p + 1 < parts.Count) sb.Append(' ');
                    continue;
                }

                // Line breaks: no trailing spaces, at most one blank line, the indentation kept.
                int breaks = 0;
                foreach (char c in ws)
                    if (c == '\n')
                        breaks++;
                bool atEnd = end == code.Length;
                if (atStart && start == 0) breaks = 0;
                if (atEnd) breaks = System.Math.Min(breaks, 1);
                string newline = ws.Contains("\r\n") ? "\r\n" : "\n";
                for (int b = 0; b < System.Math.Min(breaks, 2); b++) sb.Append(newline);
                if (!atEnd) sb.Append(ws, lastBreak + 1, ws.Length - lastBreak - 1);
            }
        }
    }
}
