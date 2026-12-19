using System.Linq;
using NUnit.Framework;

namespace Tiny.Compiler.Tests
{
    public class ParserTests
    {
        static Script Parse(string text, out DiagnosticBag diagnostics)
        {
            diagnostics = new();
            return Parser.Parse(text, diagnostics);
        }

        static Script ParseClean(string text)
        {
            Script s = Parse(text, out DiagnosticBag d);
            Assert.That(d.Items.Count, Is.EqualTo(0), string.Join("\n", d.Items));
            return s;
        }

        static string Expr(string expression)
        {
            Script s = ParseClean("x = " + expression);
            Assignment a = (Assignment)s.statements.Single();
            return AstPrinter.Print(a.value);
        }

        // ---- Precedence -----------------------------------------------------------------------

        [TestCase("1 + 2 * 3", "(1 + (2 * 3))")]
        [TestCase("1 * 2 + 3", "((1 * 2) + 3)")]
        [TestCase("1 - 2 - 3", "((1 - 2) - 3)")]
        [TestCase("8 / 4 / 2", "((8 / 4) / 2)")]
        [TestCase("a % 2 == 0", "((a % 2) == 0)")]
        [TestCase("a < b == c < d", "((a < b) == (c < d))")]
        [TestCase("a + b < c * d", "((a + b) < (c * d))")]
        [TestCase("a & b | c & d", "((a & b) | (c & d))")]
        [TestCase("a | b & c", "(a | (b & c))")]
        [TestCase("hardMode & wave % 2 == 0", "(hardMode & ((wave % 2) == 0))")]
        [TestCase("a == b & c != d", "((a == b) & (c != d))")]
        [TestCase("a & b | c", "((a & b) | c)")]
        [TestCase("!a & b", "((!a) & b)")]
        [TestCase("-a * b", "((-a) * b)")]
        [TestCase("- -a", "(-(-a))")]
        [TestCase("!!a", "(!(!a))")]
        [TestCase("(1 + 2) * 3", "((1 + 2) * 3)")]
        [TestCase("a ? b : c", "(a ? b : c)")]
        [TestCase("a ? b : c ? d : e", "(a ? b : (c ? d : e))")]
        [TestCase("a ? b ? c : d : e", "(a ? (b ? c : d) : e)")]
        [TestCase("a | b ? 1 + 2 : 3", "((a | b) ? (1 + 2) : 3)")]
        [TestCase("1 + (h ? 8 : 4)", "(1 + (h ? 8 : 4))")]
        [TestCase("\"Wave \" + w + \" done\"", "((\"Wave \" + w) + \" done\")")]
        [TestCase("-5 + 2", "(-5 + 2)")]
        [TestCase("a - 5", "(a - 5)")]
        [TestCase("a -5", "(a - 5)")]
        [TestCase("2 * 3 ^ 2", "(2 * (3 ^ 2))")]
        [TestCase("2 ^ 3 ^ 2", "(2 ^ (3 ^ 2))")]
        [TestCase("-a ^ 2", "((-a) ^ 2)")]
        [TestCase("2 ^ -a", "(2 ^ (-a))")]
        [TestCase("a ^ b % c", "((a ^ b) % c)")]
        [TestCase("(float)2 ^ -1", "(((float)2) ^ -1)")]
        [TestCase("(float)(2 ^ -1)", "((float)(2 ^ -1))")]
        [TestCase("(int) -a * b", "(((int)(-a)) * b)")]
        [TestCase("(int)a.b", "((int)a.b)")]
        [TestCase("(a) - b", "(a - b)")]
        public void Precedence(string source, string expected)
        {
            Assert.That(Expr(source), Is.EqualTo(expected));
        }

        [Test]
        public void ChainedAndKeepsEveryOperand()
        {
            // The old implementation dropped arguments of chained & and |.
            Assert.That(Expr("a & b & c & d"), Is.EqualTo("(((a & b) & c) & d)"));
            Assert.That(Expr("a | b | c | d"), Is.EqualTo("(((a | b) | c) | d)"));
        }

        [Test]
        public void CallsAndVectors()
        {
            Assert.That(Expr("Max(0.2, 1 - w * 0.15)"), Is.EqualTo("Max(0.2, (1 - (w * 0.15)))"));
            Assert.That(Expr("(5, 5.25)"), Is.EqualTo("[5, 5.25]"));
            Assert.That(Expr("(1, 2, 3)"), Is.EqualTo("[1, 2, 3]"));
            Assert.That(Expr("(5)"), Is.EqualTo("5"));
            Assert.That(Expr("F()"), Is.EqualTo("F()"));
            Assert.That(Expr("F(G(1), (1, 2))"), Is.EqualTo("F(G(1), [1, 2])"));
        }

        [Test]
        public void NegativeLiteralIsFolded()
        {
            Script s = ParseClean("x = -3");
            LiteralExpression lit = (LiteralExpression)((Assignment)s.statements[0]).value;
            Assert.That(lit.value, Is.EqualTo(-3));
            Assert.That(lit.span.Column, Is.EqualTo(5));
            Assert.That(lit.span.Length, Is.EqualTo(2));
        }

        // ---- Statements -----------------------------------------------------------------------

        [Test]
        public void Declarations()
        {
            Script s = ParseClean("int count = 10\nfloat f\nlink ILight lamp");
            VariableDeclaration d0 = (VariableDeclaration)s.statements[0];
            Assert.That(d0.typeName.text, Is.EqualTo("int"));
            Assert.That(d0.name.text, Is.EqualTo("count"));
            Assert.That(AstPrinter.Print(d0.initializer), Is.EqualTo("10"));
            VariableDeclaration d1 = (VariableDeclaration)s.statements[1];
            Assert.That(d1.initializer, Is.Null);
            VariableDeclaration d2 = (VariableDeclaration)s.statements[2];
            Assert.That(d2.isRef, Is.True);
            Assert.That(d2.initializer, Is.Null);
            Assert.That(d1.isRef, Is.False);
        }

        [TestCase("x = 1", AssignmentOperator.Assign)]
        [TestCase("x += 1", AssignmentOperator.Add)]
        [TestCase("x -= 1", AssignmentOperator.Subtract)]
        [TestCase("x *= 1", AssignmentOperator.Multiply)]
        [TestCase("x /= 1", AssignmentOperator.Divide)]
        [TestCase("x ^= 1", AssignmentOperator.Power)]
        public void Assignments(string source, AssignmentOperator op)
        {
            Assignment a = (Assignment)ParseClean(source).statements.Single();
            Assert.That(a.@operator, Is.EqualTo(op));
            Assert.That(a.target.text, Is.EqualTo("x"));
        }

        [Test]
        public void ASemicolonIsAnError()
        {
            Script s = Parse("a = 1; b = 2;\nc = 3", out DiagnosticBag d);
            Assert.That(s.statements.Count, Is.EqualTo(3));
            Assert.That(d.Items.Count(i => i.Message.Contains("remove the ';'")), Is.EqualTo(2));
            ParseClean("for (int i = 0; i < 3; i++)\n\tx = i");
        }

        [Test]
        public void IfElseIfElseIsFlat()
        {
            Script s = ParseClean("if (a)\n\tx = 1\nelse if (b)\n\tx = 2\nelse if (c)\n\tx = 3\nelse\n\tx = 4");
            IfStatement i = (IfStatement)s.statements.Single();
            Assert.That(i.branches.Count, Is.EqualTo(3));
            Assert.That(i.@else, Is.Not.Null);
            Assert.That(i.@else.statements.Count, Is.EqualTo(1));
            Assert.That(AstPrinter.Print(i.branches[2].condition), Is.EqualTo("c"));
        }

        [Test]
        public void ElseIsOnTheLineAfterTheBlock()
        {
            Script s = ParseClean("if (a)\n\tx = 1\nelse\n\tx = 2\nx = 1");
            IfStatement i = (IfStatement)s.statements[0];
            Assert.That(i.@else, Is.Not.Null);
            Assert.That(s.statements.Count, Is.EqualTo(2));
        }

        [Test]
        public void NestedBlocksEndWithTheirIndentation()
        {
            Script s = ParseClean("while (b)\n\tif (a)\n\t\tx = 1\n\t\ty = 2\n\telse\n\t\tx = 2\n\tz = 3\ntask t = fork\n\twait Frame()\nw = 4");
            Assert.That(s.statements.Count, Is.EqualTo(3));
            WhileStatement w = (WhileStatement)s.statements[0];
            Assert.That(w.body.statements.Count, Is.EqualTo(2));
            IfStatement i = (IfStatement)w.body.statements[0];
            Assert.That(i.branches[0].body.statements.Count, Is.EqualTo(2));
            Assert.That(i.@else.statements.Count, Is.EqualTo(1));
        }

        [Test]
        public void BlankAndCommentLinesDontEndABlock()
        {
            Script s = ParseClean("if (a)\n\tx = 1\n\n// note\n\t// indented note\n/* block\n   note */\n\ty = 2 /* still\nthe same line */ + 1\nz = 3");
            Assert.That(s.statements.Count, Is.EqualTo(2));
            Assert.That(((IfStatement)s.statements[0]).branches[0].body.statements.Count, Is.EqualTo(2));
        }

        [Test]
        public void ASemicolonLineIsNoBody()
        {
            Parse("while (b)\n\t;", out DiagnosticBag d);
            Assert.That(d.Items.Select(i => i.Message), Has.Some.Contains("remove the ';'").And.Some.Contains("can't be empty"));
        }

        [Test]
        public void MissingCloseParenDoesNotSwallowTheNextLines()
        {
            Parse("x = F(1, 2\ny = G(3\nz = 4\nif (a)\n\tw = 1", out DiagnosticBag d);
            Assert.That(d.Items.Select(i => i.Line), Is.EqualTo(new[] { 1, 2 }), string.Join("\n", d.Items));
        }

        [Test]
        public void While()
        {
            WhileStatement w = (WhileStatement)ParseClean("while (true)\n\twait Frame()").statements.Single();
            Assert.That(AstPrinter.Print(w.condition), Is.EqualTo("true"));
            Assert.That(w.body.statements.Count, Is.EqualTo(1));
        }

        [Test]
        public void For()
        {
            ForStatement f = (ForStatement)ParseClean("for (int i = 1; i <= n; i += 1)\n\tx += i").statements.Single();
            Assert.That(f.initializer, Is.InstanceOf<VariableDeclaration>());
            Assert.That(AstPrinter.Print(f.condition), Is.EqualTo("(i <= n)"));
            Assert.That(((Assignment)f.step).@operator, Is.EqualTo(AssignmentOperator.Add));
            Assert.That(f.body.statements.Count, Is.EqualTo(1));
        }

        [Test]
        public void ForWithEmptyParts()
        {
            ForStatement f = (ForStatement)ParseClean("for (;;)\n\tx = 1").statements.Single();
            Assert.That(f.initializer, Is.Null);
            Assert.That(f.condition, Is.Null);
            Assert.That(f.step, Is.Null);
        }

        [Test]
        public void ForHeaderMustFitOnOneLine()
        {
            Parse("for (int i = 0;\n\ti < 3;\n\ti += 1)\n\tx += i", out DiagnosticBag d);
            Assert.That(d.Items.Select(i => i.Message), Is.All.Contains("must fit on one line"));
            Assert.That(d.Items.Select(i => i.Line), Is.EqualTo(new[] { 2, 3 }));
        }

        [Test]
        public void Forks()
        {
            Script s = ParseClean("task a = fork\n\twait Spawn(l, g, 1, 0.5)\nfork\n\twait Frame()\nt = fork\n\tF()\nfork\n\tG()");
            VariableDeclaration d = (VariableDeclaration)s.statements[0];
            ForkExpression f = (ForkExpression)d.initializer;
            Assert.That(f.body.statements.Count, Is.EqualTo(1));
            ForkExpression block = (ForkExpression)((ExpressionStatement)s.statements[1]).expression;
            Assert.That(block.body.statements.Count, Is.EqualTo(1));
            Assert.That(((Assignment)s.statements[2]).value, Is.InstanceOf<ForkExpression>());
            Assert.That(((ExpressionStatement)s.statements[3]).expression, Is.InstanceOf<ForkExpression>());
        }

        [Test]
        public void HeaderRows()
        {
            Script s = ParseClean("in  Vector2 hitDir = (1, 0)\nin  IStats  target\nout float   damage = 0\nout int n\n\nx = 1");
            Assert.That(s.header.Count, Is.EqualTo(4));
            Assert.That(s.statements.Take(4), Is.EqualTo(s.header.Select(r => r.statement))); // each row's line is a statement too
            Assert.That(s.header[0].isOutput, Is.False);
            Assert.That(s.header[0].typeName.text, Is.EqualTo("Vector2"));
            Assert.That(s.header[0].name.text, Is.EqualTo("hitDir"));
            Assert.That(AstPrinter.Print(s.header[0].@default), Is.EqualTo("[1, 0]"));
            Assert.That(s.header[1].@default, Is.Null);
            Assert.That(s.header[2].isOutput, Is.True);
            Assert.That(s.header[3].@default, Is.Null);
            Assert.That(s.statements.Count, Is.EqualTo(5));
        }

        [Test]
        public void CommentsBetweenHeaderRows()
        {
            Script s = ParseClean("// inputs\nin int a = 1 // first\n// outputs\nout int b = 2\n");
            Assert.That(s.header.Count, Is.EqualTo(2));
        }

        [Test]
        public void StatementSpans()
        {
            Script s = ParseClean("x = 1\nif (a)\n\ty = 2\n\tz = 3");
            Statement i = s.statements[1];
            Assert.That(i.span.Line, Is.EqualTo(2));
            Assert.That(i.span.Column, Is.EqualTo(1));
            Statement inner = ((IfStatement)i).branches[0].body.statements[0];
            Assert.That(inner.span.Line, Is.EqualTo(3));
            Assert.That(inner.span.Column, Is.EqualTo(2));
            // The if ends with its last statement, not on the next line.
            Assert.That(i.span.End, Is.EqualTo(s.statements[1].span.Start + "if (a)\n\ty = 2\n\tz = 3".Length));
        }

        // ---- Syntax errors --------------------------------------------------------------------

        static Diagnostic SingleError(string source)
        {
            Parse(source, out DiagnosticBag d);
            Assert.That(d.Items.Count, Is.EqualTo(1), string.Join("\n", d.Items));
            return d.Items[0];
        }

        [Test]
        public void MissingCloseParenIsReportedAfterTheLastCharacter()
        {
            Diagnostic d = SingleError("x = Max(1, 2\ny = 1");
            Assert.That(d.Message, Does.Contain("Expected ')'"));
            Assert.That(d.Line, Is.EqualTo(1));
            Assert.That(d.Column, Is.EqualTo(13));
            Assert.That(d.Span.Length, Is.EqualTo(0));
        }

        [Test]
        public void AnIndentedBlockIsRequired()
        {
            Diagnostic d = SingleError("if (a) x = 1");
            Assert.That(d.Message, Does.Contain("Only 'break', 'continue' or 'return' can follow on the line of 'if' or 'else'"));
            d = SingleError("if (a)\nx = 1");
            Assert.That(d.Message, Does.Contain("Expected an indented block on the next line"));
            d = SingleError("while (a)\nx = 1");
            Assert.That(d.Message, Does.Contain("Expected an indented block on the next line"));
            Assert.That(d.Line, Is.EqualTo(1));
            Assert.That(d.Column, Is.EqualTo(10));
        }

        [Test]
        public void BracesAreAnError()
        {
            Parse("while (a) {\n\tx = 1\n}", out DiagnosticBag d);
            Assert.That(d.Items.Count, Is.EqualTo(2), string.Join("\n", d.Items));
            Assert.That(d.Items[0].Message, Does.Contain("'{' is not used"));
            Assert.That(d.Items[1].Message, Does.Contain("'}' is not used"));
        }

        [Test]
        public void LeadingSpacesAreAnError()
        {
            Diagnostic d = SingleError("if (a)\n    x = 1\n\ty = 2");
            Assert.That(d.Message, Does.Contain("can't start with spaces"));
            Assert.That(d.Line, Is.EqualTo(2));
            Assert.That(d.Column, Is.EqualTo(1));
            Assert.That(d.Span.Length, Is.EqualTo(4));
            Assert.That(SingleError("if (a)\n\t y = 2").Message, Does.Contain("can't start with spaces"));
            // A blank line with spaces is fine.
            ParseClean("x = 1\n   \ny = 2");
        }

        [Test]
        public void UnexpectedIndentation()
        {
            Parse("x = 1\n\t\ty = 2\nz = 3", out DiagnosticBag d);
            Assert.That(d.Items.Single().Message, Does.Contain("Unexpected indentation"));
            Assert.That(d.Items.Single().Line, Is.EqualTo(2));
        }

        [Test]
        public void ElseWithoutIf()
        {
            Assert.That(SingleError("else\n\tx = 1").Message, Does.Contain("'else' without"));
        }

        [Test]
        public void ExpressionIsNotAStatement()
        {
            Assert.That(SingleError("x + 1").Message, Does.Contain("Only declarations, assignments and calls"));
            Assert.That(SingleError("x == 1").Message, Does.Contain("Did you mean '='"));
        }

        [Test]
        public void TwoStatementsOnOneLineNeedASemicolon()
        {
            Diagnostic d = SingleError("x = 1 y = 2");
            Assert.That(d.Message, Does.Contain("Expected the end of the statement"));
            Assert.That(d.Column, Is.EqualTo(7));
        }

        [Test]
        public void IncrementAndDecrementStatements()
        {
            Script s = ParseClean("for (int i = 0; i < 3; i++)\n\tn--");
            ForStatement f = (ForStatement)s.statements[0];
            Assert.That(((Assignment)f.step).@operator, Is.EqualTo(AssignmentOperator.Increment));
            Assignment n = (Assignment)f.body.statements[0];
            Assert.That(n.@operator, Is.EqualTo(AssignmentOperator.Decrement));
            Assert.That(n.target.text, Is.EqualTo("n"));
            Assert.That(Expr("- -a"), Is.EqualTo("(-(-a))"));
        }

        [Test]
        public void IncrementIsOnlyAPostfixStatement()
        {
            Assert.That(SingleError("++i").Message, Does.Contain("goes after the variable: write i++"));
            Assert.That(SingleError("x = i++").Message, Does.Contain("must be a statement on its own"));
        }

        [Test]
        public void KeywordAsName()
        {
            Assert.That(SingleError("int for = 3").Message, Does.Contain("'for' is a keyword"));
            Assert.That(SingleError("int return = 3").Message, Does.Contain("'return' is a keyword"));
        }

        [Test]
        public void ReturnTakesAnOptionalValue()
        {
            Assert.That(((ReturnStatement)ParseClean("return a + 1").statements[0]).value, Is.InstanceOf<BinaryExpression>());
            Assert.That(((ReturnStatement)ParseClean("return\nb = 1").statements[0]).value, Is.Null);
            Assert.That(SingleError("return 1 2").Span.Line, Is.EqualTo(1));
        }

        [Test]
        public void LinkRowErrors()
        {
            Assert.That(SingleError("link ILight lamp = x").Message, Does.Contain("A link row has no value"));
            Assert.That(SingleError("if (a)\n\tlink ILight lamp").Message, Does.Contain("can't be inside a block"));
            Assert.That(SingleError("link lamp").Message, Does.Contain("a name"));
        }

        [Test]
        public void ForkOnlyAtStatementLevel()
        {
            Assert.That(SingleError("x = 1 + fork\n\tF()").Message, Does.Contain("'fork' must start a statement"));
            Assert.That(SingleError("fork").Message, Does.Contain("'fork' needs an indented block under it"));
        }

        [Test]
        public void RowsMayStandAmongTheCode()
        {
            Script s = ParseClean("x = 1\nout int b = 2\ny = 2\nin int a = 1\n// end");
            Assert.That(s.header.Select(r => r.name.text), Is.EqualTo(new[] { "b", "a" }));
            Assert.That(s.header[0].span.Line, Is.EqualTo(2));
            Assert.That(s.statements.Select(st => st.GetType().Name), Is.EqualTo(new[] { "Assignment", "RowStatement", "Assignment", "RowStatement" }));
        }

        [Test]
        public void RowsCantBeInsideABlock()
        {
            Assert.That(SingleError("if (a)\n\tin int b = 1").Message, Does.Contain("can't be inside a block"));
        }

        [Test]
        public void TheOldBracketRowIsAnError()
        {
            Parse("[In] int a = 1", out DiagnosticBag d);
            Assert.That(d.HasErrors, Is.True);
        }

        [Test]
        public void RowKeywordsAreStillNames()
        {
            Parse("int out = 1\nout = 2\nlist<int> link = []\nlink.Add(out)", out DiagnosticBag d);
            Assert.That(d.HasErrors, Is.False);
        }

        [Test]
        public void EmptyParentheses()
        {
            Assert.That(SingleError("x = ()").Message, Does.Contain("Empty"));
        }

        [Test]
        public void BareBlockIsAnError()
        {
            Assert.That(SingleError("\tx = 1").Message, Does.Contain("Unexpected indentation"));
        }

        [Test]
        public void ErrorsInSeveralStatementsAreAllReported()
        {
            Parse("x = 1 +\ny = 2 2\nz = *3\nw = 4", out DiagnosticBag d);
            Assert.That(d.Items.Count, Is.GreaterThanOrEqualTo(3), string.Join("\n", d.Items));
            Assert.That(d.Items.Select(i => i.Line).Distinct().Count(), Is.GreaterThanOrEqualTo(3));
        }

        [Test]
        public void MissingConditionParenthesis()
        {
            Parse("if a > b\n\tx = 1", out DiagnosticBag d);
            Assert.That(d.Items.Count, Is.EqualTo(1), string.Join("\n", d.Items));
            Assert.That(d.Items[0].Message, Does.Contain("'(' after 'if'"));
        }
    }
}
