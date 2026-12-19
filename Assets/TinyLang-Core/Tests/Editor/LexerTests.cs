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
            diagnostics = new();
            return Lexer.Tokenize(text, diagnostics);
        }

        static TokenKind[] Kinds(string text)
        {
            List<Token> tokens = Lex(text, out DiagnosticBag d);
            Assert.That(d.HasErrors, Is.False, string.Join("\n", d.Items));
            return tokens.Select(t => t.kind).ToArray();
        }

        [Test]
        public void KeywordsMatchOnlyWholeWords()
        {
            List<Token> tokens = Lex("forward iffy whileX fork forks true trueish", out _);
            Assert.That(tokens.Select(t => t.kind), Is.EqualTo(new[]
            {
                TokenKind.Identifier, TokenKind.Identifier, TokenKind.Identifier, TokenKind.Fork,
                TokenKind.Identifier, TokenKind.True, TokenKind.Identifier, TokenKind.EndOfFile,
            }));
            Assert.That(tokens[0].text, Is.EqualTo("forward"));
        }

        [Test]
        public void Numbers()
        {
            List<Token> tokens = Lex("10 2.5 0.25f 3f 007", out DiagnosticBag d);
            Assert.That(d.HasErrors, Is.False);
            Assert.That(tokens[0].kind, Is.EqualTo(TokenKind.IntLiteral));
            Assert.That(tokens[0].value, Is.EqualTo(10));
            Assert.That(tokens[1].kind, Is.EqualTo(TokenKind.FloatLiteral));
            Assert.That(tokens[1].value, Is.EqualTo(2.5f));
            Assert.That(tokens[2].value, Is.EqualTo(0.25f));
            Assert.That(tokens[3].kind, Is.EqualTo(TokenKind.FloatLiteral));
            Assert.That(tokens[3].value, Is.EqualTo(3f));
            Assert.That(tokens[4].value, Is.EqualTo(7));
        }

        [Test]
        public void ANumberMayStartWithItsPoint()
        {
            List<Token> tokens = Lex(".5 .25f a.b", out DiagnosticBag d);
            Assert.That(d.HasErrors, Is.False);
            Assert.That(tokens[0].kind, Is.EqualTo(TokenKind.FloatLiteral));
            Assert.That(tokens[0].value, Is.EqualTo(0.5f));
            Assert.That(tokens[1].value, Is.EqualTo(0.25f));
            Assert.That(tokens[3].kind, Is.EqualTo(TokenKind.Dot));
            // 1. is not a number: a digit must follow the point.
            tokens = Lex("1.", out _);
            Assert.That(tokens[0].kind, Is.EqualTo(TokenKind.IntLiteral));
            Assert.That(tokens[1].kind, Is.EqualTo(TokenKind.Dot));
        }

        [Test]
        public void FloatsUseInvariantCulture()
        {
            CultureInfo old = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new("hu-HU");
                List<Token> tokens = Lex("1.5", out _);
                Assert.That(tokens[0].value, Is.EqualTo(1.5f));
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
            Assert.That(tokens[0].kind, Is.EqualTo(TokenKind.StringLiteral));
            Assert.That(tokens[0].value, Is.EqualTo("Wave \"1\"\n"));
        }

        [Test]
        public void UnterminatedStringStopsAtLineEnd()
        {
            List<Token> tokens = Lex("\"abc\nx", out DiagnosticBag d);
            Assert.That(d.Items.Single().Message, Does.Contain("Unterminated string"));
            Assert.That(tokens.Select(t => t.kind), Is.EqualTo(new[]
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
            Assert.That(Kinds("+ += ++ - -= -- * *= / /= ^ ^= % ! != = == < <= > >= & | ? :"), Is.EqualTo(new[]
            {
                TokenKind.Plus, TokenKind.PlusAssign, TokenKind.PlusPlus, TokenKind.Minus, TokenKind.MinusAssign, TokenKind.MinusMinus,
                TokenKind.Star, TokenKind.StarAssign, TokenKind.Slash, TokenKind.SlashAssign, TokenKind.Caret, TokenKind.CaretAssign,
                TokenKind.Percent, TokenKind.Bang, TokenKind.NotEqual, TokenKind.Assign, TokenKind.Equal,
                TokenKind.Less, TokenKind.LessEqual, TokenKind.Greater, TokenKind.GreaterEqual,
                TokenKind.And, TokenKind.Or, TokenKind.Question, TokenKind.Colon,
                TokenKind.EndOfFile,
            }));
        }

        [Test]
        public void DoubleAndAndOrAreErrors()
        {
            Lex("a && b || c", out DiagnosticBag d);
            Assert.That(d.Items.Select(i => i.Message), Is.EqualTo(new[]
            {
                "Write '&' instead of '&&': TinyLang's '&' is already lazy (the right side runs only when needed)",
                "Write '|' instead of '||': TinyLang's '|' is already lazy (the right side runs only when needed)",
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
        public void BlockCommentsAreWhitespace()
        {
            Assert.That(Kinds("a /* ( { */ + b"), Is.EqualTo(new[]
            {
                TokenKind.Identifier, TokenKind.Plus, TokenKind.Identifier, TokenKind.EndOfFile,
            }));
            // Spanning lines: no NewLine, and the code after '*/' continues the line.
            Assert.That(Kinds("a /* one\ntwo\n\t\tthree */ b\nc"), Is.EqualTo(new[]
            {
                TokenKind.Identifier, TokenKind.Identifier, TokenKind.NewLine, TokenKind.Identifier, TokenKind.EndOfFile,
            }));
        }

        [Test]
        public void BlockCommentsNest()
        {
            Assert.That(Kinds("/* a /* b */ c */ x"), Is.EqualTo(new[] { TokenKind.Identifier, TokenKind.EndOfFile }));
        }

        [Test]
        public void BlockCommentLinesKeepTheIndentation()
        {
            Assert.That(Kinds("if (a)\n\tx\n/* note\n*/\n\ty\n\t/* c */ z"), Is.EqualTo(new[]
            {
                TokenKind.If, TokenKind.OpenParen, TokenKind.Identifier, TokenKind.CloseParen, TokenKind.NewLine,
                TokenKind.Indent, TokenKind.Identifier, TokenKind.NewLine, TokenKind.Identifier, TokenKind.NewLine,
                TokenKind.Identifier, TokenKind.NewLine, TokenKind.Dedent, TokenKind.EndOfFile,
            }));
        }

        [Test]
        public void UnclosedBlockCommentIsAnError()
        {
            List<Token> tokens = Lex("a\n/* x /* y */\nb", out DiagnosticBag d);
            Assert.That(d.Items.Single().Message, Does.Contain("Unclosed comment"));
            Assert.That(d.Items.Single().Line, Is.EqualTo(2));
            Assert.That(tokens.Select(t => t.kind), Is.EqualTo(new[] { TokenKind.Identifier, TokenKind.EndOfFile }));
        }

        [Test]
        public void ALineOneTabDeeperContinuesInsideParentheses()
        {
            Assert.That(Kinds("F(1,\n\t2)\nx"), Is.EqualTo(new[]
            {
                TokenKind.Identifier, TokenKind.OpenParen, TokenKind.IntLiteral, TokenKind.Comma,
                TokenKind.IntLiteral, TokenKind.CloseParen, TokenKind.NewLine, TokenKind.Identifier,
                TokenKind.EndOfFile,
            }));
        }

        [Test]
        public void UnclosedParenthesisDoesNotSwallowTheBlock()
        {
            // The line after "if (a" doesn't continue the brackets (no comma or operator), so it is code again.
            Assert.That(Kinds("if (a\n\tx"), Is.EqualTo(new[]
            {
                TokenKind.If, TokenKind.OpenParen, TokenKind.Identifier, TokenKind.NewLine, TokenKind.Indent,
                TokenKind.Identifier, TokenKind.NewLine, TokenKind.Dedent, TokenKind.EndOfFile,
            }));
        }

        [Test]
        public void TabsMakeIndentAndDedent()
        {
            Assert.That(Kinds("loop\n\tloop\n\t\tc\n\n\t// note\nd"), Is.EqualTo(new[]
            {
                TokenKind.Loop, TokenKind.NewLine, TokenKind.Indent, TokenKind.Loop, TokenKind.NewLine,
                TokenKind.Indent, TokenKind.Identifier, TokenKind.NewLine, TokenKind.Dedent, TokenKind.Dedent,
                TokenKind.Identifier, TokenKind.EndOfFile,
            }));
        }

        [Test]
        public void AStringMaySpanLines()
        {
            // The line break is in the text, the next line's indentation isn't.
            List<Token> tokens = Lex("s = \"north, \r\n\tjumping\\t\"\nx", out DiagnosticBag d);
            Assert.That(d.Items, Is.Empty);
            Assert.That(tokens[2].value, Is.EqualTo("north, \njumping\t"));
            Assert.That(tokens[4].span.Line, Is.EqualTo(3));
            // Like any continued line: exactly one tab deeper, and no spaces.
            foreach (string wrong in new[] { "s = \"a\nb\"", "s = \"a\n\t\tb\"", "s = \"a\n\t b\"" })
            {
                Lex(wrong, out d);
                Assert.That(d.Items.Single().Message, Does.Contain("exactly one tab deeper"), wrong);
            }
            // A missing quote: only its line, the next string stays whole.
            tokens = Lex("a = \"abc\nb = \"x\"", out d);
            Assert.That(d.Items.Single().Message, Does.Contain("Unterminated string"));
            Assert.That(tokens.Where(t => t.kind == TokenKind.StringLiteral).Select(t => (string)t.value), Is.EqualTo(new[] { "abc", "x" }));
        }

        [Test]
        public void ALineOneTabDeeperContinuesTheStatement()
        {
            // Not under a block opener: the deeper lines go on with the statement, at one level.
            Assert.That(Kinds("a = b +\n\tc +\n\td\ne"), Is.EqualTo(new[]
            {
                TokenKind.Identifier, TokenKind.Assign, TokenKind.Identifier, TokenKind.Plus, TokenKind.Identifier,
                TokenKind.Plus, TokenKind.Identifier, TokenKind.NewLine, TokenKind.Identifier, TokenKind.EndOfFile,
            }));
            // A line that opens a block must fit on one line: wrapping it inside its open '(' is an error.
            List<Token> header = Lex("if (a &\n\tb)\n\tc", out DiagnosticBag h);
            Assert.That(h.Items.Single().Message, Does.Contain("must fit on one line"));
            Assert.That(header.Select(t => t.kind), Is.EqualTo(new[]
            {
                TokenKind.If, TokenKind.OpenParen, TokenKind.Identifier, TokenKind.And, TokenKind.Identifier,
                TokenKind.CloseParen, TokenKind.NewLine, TokenKind.Indent, TokenKind.Identifier, TokenKind.NewLine,
                TokenKind.Dedent, TokenKind.EndOfFile,
            }));
            Lex("for (int i = 0;\n\ti < 3; i++)\n\tc = i", out DiagnosticBag f);
            Assert.That(f.Items.Single().Message, Does.Contain("must fit on one line"));
            Lex("F(1,\n\t\t2)", out DiagnosticBag d);
            Assert.That(d.Items.Single().Message, Does.Contain("exactly one tab deeper"));
        }

        [Test]
        public void SpacesAtTheStartOfALineAreAnError()
        {
            Lex("a\n  b", out DiagnosticBag d);
            Assert.That(d.Items.Single().Message, Does.Contain("can't start with spaces"));
            Lex("a\n\t b", out d);
            Assert.That(d.Items.Single().Message, Does.Contain("can't start with spaces"));
            Lex("a\n   \nb", out d);
            Assert.That(d.HasErrors, Is.False);
        }

        [Test]
        public void BracesAreReportedAndSkipped()
        {
            List<Token> tokens = Lex("a { b }", out DiagnosticBag d);
            Assert.That(d.Items.Count, Is.EqualTo(2));
            Assert.That(tokens.Count(t => t.kind == TokenKind.Identifier), Is.EqualTo(2));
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
        public void Link()
        {
            Assert.That(Kinds("link ILight lamp"), Is.EqualTo(new[]
            {
                TokenKind.Identifier, TokenKind.Identifier, TokenKind.Identifier, TokenKind.EndOfFile,
            }));
            Lex("@Ref", out DiagnosticBag d);
            Assert.That(d.Items.Single().Message, Does.Contain("Unexpected character '@'"));
        }

        [Test]
        public void LineAndColumn()
        {
            List<Token> tokens = Lex("a\n\t\tbb = 3", out _);
            Token bb = tokens.First(t => t.text == "bb");
            Assert.That(bb.span.Line, Is.EqualTo(2));
            Assert.That(bb.span.Column, Is.EqualTo(3));
            Assert.That(bb.span.Length, Is.EqualTo(2));
            Token three = tokens.First(t => t.kind == TokenKind.IntLiteral);
            Assert.That(three.span.Column, Is.EqualTo(8));
        }

        [Test]
        public void CrLfCountsAsOneLine()
        {
            List<Token> tokens = Lex("a\r\nb\r\nc", out _);
            Assert.That(tokens.Last(t => t.kind == TokenKind.Identifier).span.Line, Is.EqualTo(3));
        }

        [Test]
        public void UnexpectedCharacterIsReportedAndSkipped()
        {
            List<Token> tokens = Lex("a # b", out DiagnosticBag d);
            Assert.That(d.Items.Single().Message, Does.Contain("Unexpected character '#'"));
            Assert.That(d.Items.Single().Span.Column, Is.EqualTo(3));
            Assert.That(tokens.Count(t => t.kind == TokenKind.Identifier), Is.EqualTo(2));
        }

        [Test]
        public void NullAndEmptyInput()
        {
            Assert.That(Lex(null, out _).Single().kind, Is.EqualTo(TokenKind.EndOfFile));
            Assert.That(Lex("", out _).Single().kind, Is.EqualTo(TokenKind.EndOfFile));
        }
    }
}
