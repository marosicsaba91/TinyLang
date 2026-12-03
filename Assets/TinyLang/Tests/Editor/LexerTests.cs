using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;

namespace Tiny.Compiler.Tests
{
    public class LexerTests
    {
        static List<Token> Lex(string text, out DiagnosticBag diagnostics)
        {
            diagnostics = new DiagnosticBag();
            return Lexer.Tokenize(text, diagnostics);
        }

        static TokenKind[] Kinds(string text)
        {
            List<Token> tokens = Lex(text, out DiagnosticBag d);
            Assert.That(d.HasErrors, Is.False, string.Join("\n", d.Items));
            return tokens.Select(t => t.Kind).ToArray();
        }

        [Test]
        public void KeywordsMatchOnlyWholeWords()
        {
            List<Token> tokens = Lex("forward iffy whileX fork forks true trueish", out _);
            Assert.That(tokens.Select(t => t.Kind), Is.EqualTo(new[]
            {
                TokenKind.Identifier, TokenKind.Identifier, TokenKind.Identifier, TokenKind.Fork,
                TokenKind.Identifier, TokenKind.True, TokenKind.Identifier, TokenKind.EndOfFile,
            }));
            Assert.That(tokens[0].Text, Is.EqualTo("forward"));
        }

        [Test]
        public void Numbers()
        {
            List<Token> tokens = Lex("10 2.5 0.25f 3f 007", out DiagnosticBag d);
            Assert.That(d.HasErrors, Is.False);
            Assert.That(tokens[0].Kind, Is.EqualTo(TokenKind.IntLiteral));
            Assert.That(tokens[0].Value, Is.EqualTo(10));
            Assert.That(tokens[1].Kind, Is.EqualTo(TokenKind.FloatLiteral));
            Assert.That(tokens[1].Value, Is.EqualTo(2.5f));
            Assert.That(tokens[2].Value, Is.EqualTo(0.25f));
            Assert.That(tokens[3].Kind, Is.EqualTo(TokenKind.FloatLiteral));
            Assert.That(tokens[3].Value, Is.EqualTo(3f));
            Assert.That(tokens[4].Value, Is.EqualTo(7));
        }

        [Test]
        public void FloatsUseInvariantCulture()
        {
            CultureInfo old = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("hu-HU");
                List<Token> tokens = Lex("1.5", out _);
                Assert.That(tokens[0].Value, Is.EqualTo(1.5f));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = old;
            }
        }

        [Test]
        public void IntOverflowIsAnError()
        {
            Lex("99999999999", out DiagnosticBag d);
            Assert.That(d.Items.Single().Message, Does.Contain("too large for an int"));
        }

        [Test]
        public void NumberGluedToLettersIsAnError()
        {
            Lex("12abc", out DiagnosticBag d);
            Assert.That(d.Items.Single().Message, Does.Contain("not a valid number"));
        }

        [Test]
        public void Strings()
        {
            List<Token> tokens = Lex("\"Wave \\\"1\\\"\\n\"", out DiagnosticBag d);
            Assert.That(d.HasErrors, Is.False);
            Assert.That(tokens[0].Kind, Is.EqualTo(TokenKind.StringLiteral));
            Assert.That(tokens[0].Value, Is.EqualTo("Wave \"1\"\n"));
        }

        [Test]
        public void UnterminatedStringStopsAtLineEnd()
        {
            List<Token> tokens = Lex("\"abc\nx", out DiagnosticBag d);
            Assert.That(d.Items.Single().Message, Does.Contain("Unterminated string"));
            Assert.That(tokens.Select(t => t.Kind), Is.EqualTo(new[]
            {
                TokenKind.StringLiteral, TokenKind.NewLine, TokenKind.Identifier, TokenKind.EndOfFile,
            }));
        }

        [Test]
        public void UnknownEscapeIsAnError()
        {
            Lex("\"a\\qb\"", out DiagnosticBag d);
            Assert.That(d.Items.Single().Message, Does.Contain("Unknown escape"));
        }

        [Test]
        public void Operators()
        {
            Assert.That(Kinds("+ += - -= * *= / /= % ! != = == < <= > >= & && | || ? :"), Is.EqualTo(new[]
            {
                TokenKind.Plus, TokenKind.PlusAssign, TokenKind.Minus, TokenKind.MinusAssign,
                TokenKind.Star, TokenKind.StarAssign, TokenKind.Slash, TokenKind.SlashAssign,
                TokenKind.Percent, TokenKind.Bang, TokenKind.NotEqual, TokenKind.Assign, TokenKind.Equal,
                TokenKind.Less, TokenKind.LessEqual, TokenKind.Greater, TokenKind.GreaterEqual,
                TokenKind.And, TokenKind.And, TokenKind.Or, TokenKind.Or, TokenKind.Question, TokenKind.Colon,
                TokenKind.EndOfFile,
            }));
        }

        [Test]
        public void CommentsAreSkipped()
        {
            Assert.That(Kinds("a // comment ( {\nb"), Is.EqualTo(new[]
            {
                TokenKind.Identifier, TokenKind.NewLine, TokenKind.Identifier, TokenKind.EndOfFile,
            }));
        }

        [Test]
        public void NewLinesInsideParenthesesAreIgnored()
        {
            Assert.That(Kinds("F(1,\n 2)\nx"), Is.EqualTo(new[]
            {
                TokenKind.Identifier, TokenKind.OpenParen, TokenKind.IntLiteral, TokenKind.Comma,
                TokenKind.IntLiteral, TokenKind.CloseParen, TokenKind.NewLine, TokenKind.Identifier,
                TokenKind.EndOfFile,
            }));
        }

        [Test]
        public void BraceResetsParenthesisNesting()
        {
            // The unclosed '(' must not swallow the new lines after the '{'.
            TokenKind[] kinds = Lex("if (a {\nx\n}", out _).Select(t => t.Kind).ToArray();
            Assert.That(kinds.Count(k => k == TokenKind.NewLine), Is.EqualTo(2));
        }

        [Test]
        public void ConsecutiveNewLinesCollapse()
        {
            Assert.That(Kinds("a\n\n\r\n  \nb"), Is.EqualTo(new[]
            {
                TokenKind.Identifier, TokenKind.NewLine, TokenKind.Identifier, TokenKind.EndOfFile,
            }));
        }

        [Test]
        public void Ref()
        {
            Assert.That(Kinds("ILight lamp = @Ref"), Is.EqualTo(new[]
            {
                TokenKind.Identifier, TokenKind.Identifier, TokenKind.Assign, TokenKind.Ref, TokenKind.EndOfFile,
            }));
            Lex("@ref", out DiagnosticBag d);
            Assert.That(d.Items.Single().Message, Does.Contain("Only @Ref"));
        }

        [Test]
        public void LineAndColumn()
        {
            List<Token> tokens = Lex("a\n  bb = 3", out _);
            Token bb = tokens[2];
            Assert.That(bb.Text, Is.EqualTo("bb"));
            Assert.That(bb.Span.Line, Is.EqualTo(2));
            Assert.That(bb.Span.Column, Is.EqualTo(3));
            Assert.That(bb.Span.Length, Is.EqualTo(2));
            Token three = tokens[4];
            Assert.That(three.Span.Column, Is.EqualTo(8));
        }

        [Test]
        public void CrLfCountsAsOneLine()
        {
            List<Token> tokens = Lex("a\r\nb\r\nc", out _);
            Assert.That(tokens.Last(t => t.Kind == TokenKind.Identifier).Span.Line, Is.EqualTo(3));
        }

        [Test]
        public void UnexpectedCharacterIsReportedAndSkipped()
        {
            List<Token> tokens = Lex("a # b", out DiagnosticBag d);
            Assert.That(d.Items.Single().Message, Does.Contain("Unexpected character '#'"));
            Assert.That(d.Items.Single().Span.Column, Is.EqualTo(3));
            Assert.That(tokens.Count(t => t.Kind == TokenKind.Identifier), Is.EqualTo(2));
        }

        [Test]
        public void NullAndEmptyInput()
        {
            Assert.That(Lex(null, out _).Single().Kind, Is.EqualTo(TokenKind.EndOfFile));
            Assert.That(Lex("", out _).Single().Kind, Is.EqualTo(TokenKind.EndOfFile));
        }
    }
}
