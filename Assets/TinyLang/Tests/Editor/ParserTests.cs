using System.Linq;
using NUnit.Framework;

namespace Tiny.Compiler.Tests
{
    public class ParserTests
    {
        static Script Parse(string text, out DiagnosticBag diagnostics)
        {
            diagnostics = new DiagnosticBag();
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
            Assignment a = (Assignment)s.Statements.Single();
            return AstPrinter.Print(a.Value);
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
        [TestCase("a && b || c", "((a & b) | c)")]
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
            LiteralExpression lit = (LiteralExpression)((Assignment)s.Statements[0]).Value;
            Assert.That(lit.Value, Is.EqualTo(-3));
            Assert.That(lit.Span.Column, Is.EqualTo(5));
            Assert.That(lit.Span.Length, Is.EqualTo(2));
        }

        // ---- Statements -----------------------------------------------------------------------

        [Test]
        public void Declarations()
        {
            Script s = ParseClean("int count = 10\nfloat f\nILight lamp = @Ref");
            VariableDeclaration d0 = (VariableDeclaration)s.Statements[0];
            Assert.That(d0.TypeName.Text, Is.EqualTo("int"));
            Assert.That(d0.Name.Text, Is.EqualTo("count"));
            Assert.That(AstPrinter.Print(d0.Initializer), Is.EqualTo("10"));
            VariableDeclaration d1 = (VariableDeclaration)s.Statements[1];
            Assert.That(d1.Initializer, Is.Null);
            VariableDeclaration d2 = (VariableDeclaration)s.Statements[2];
            Assert.That(d2.Initializer, Is.InstanceOf<RefExpression>());
        }

        [TestCase("x = 1", AssignmentOperator.Assign)]
        [TestCase("x += 1", AssignmentOperator.Add)]
        [TestCase("x -= 1", AssignmentOperator.Subtract)]
        [TestCase("x *= 1", AssignmentOperator.Multiply)]
        [TestCase("x /= 1", AssignmentOperator.Divide)]
        public void Assignments(string source, AssignmentOperator op)
        {
            Assignment a = (Assignment)ParseClean(source).Statements.Single();
            Assert.That(a.Operator, Is.EqualTo(op));
            Assert.That(a.Target.Text, Is.EqualTo("x"));
        }

        [Test]
        public void SemicolonsAlsoSeparateStatements()
        {
            Script s = ParseClean("a = 1; b = 2;\nc = 3");
            Assert.That(s.Statements.Count, Is.EqualTo(3));
        }

        [Test]
        public void IfElseIfElseIsFlat()
        {
            Script s = ParseClean("if (a) {\n x = 1\n} else if (b) {\n x = 2\n} else if (c) { x = 3 } else {\n x = 4\n}");
            IfStatement i = (IfStatement)s.Statements.Single();
            Assert.That(i.Branches.Count, Is.EqualTo(3));
            Assert.That(i.Else, Is.Not.Null);
            Assert.That(i.Else.Statements.Count, Is.EqualTo(1));
            Assert.That(AstPrinter.Print(i.Branches[2].Condition), Is.EqualTo("c"));
        }

        [Test]
        public void ElseMayStartOnTheNextLine()
        {
            Script s = ParseClean("if (a) {\n}\nelse {\n}\nx = 1");
            IfStatement i = (IfStatement)s.Statements[0];
            Assert.That(i.Else, Is.Not.Null);
            Assert.That(s.Statements.Count, Is.EqualTo(2));
        }

        [Test]
        public void BraceOnItsOwnLine()
        {
            Script s = ParseClean("if (a)\n{\n x = 1\n}\nelse\n{\n x = 2\n}\nwhile (b)\n{\n}\ntask t = fork\n{\n}");
            Assert.That(s.Statements.Count, Is.EqualTo(3));
            Assert.That(((IfStatement)s.Statements[0]).Else.Statements.Count, Is.EqualTo(1));
        }

        [Test]
        public void MissingCloseParenDoesNotSwallowTheNextLines()
        {
            Parse("x = F(1, 2\ny = G(3\nz = 4\nif (a) {\n  w = 1\n}", out DiagnosticBag d);
            Assert.That(d.Items.Select(i => i.Line), Is.EqualTo(new[] { 1, 2 }), string.Join("\n", d.Items));
        }

        [Test]
        public void While()
        {
            WhileStatement w = (WhileStatement)ParseClean("while (true) {\n WaitFrame()\n}").Statements.Single();
            Assert.That(AstPrinter.Print(w.Condition), Is.EqualTo("true"));
            Assert.That(w.Body.Statements.Count, Is.EqualTo(1));
        }

        [Test]
        public void For()
        {
            ForStatement f = (ForStatement)ParseClean("for (int i = 1; i <= n; i += 1) {\n x += i\n}").Statements.Single();
            Assert.That(f.Initializer, Is.InstanceOf<VariableDeclaration>());
            Assert.That(AstPrinter.Print(f.Condition), Is.EqualTo("(i <= n)"));
            Assert.That(((Assignment)f.Step).Operator, Is.EqualTo(AssignmentOperator.Add));
            Assert.That(f.Body.Statements.Count, Is.EqualTo(1));
        }

        [Test]
        public void ForWithEmptyParts()
        {
            ForStatement f = (ForStatement)ParseClean("for (;;) { }").Statements.Single();
            Assert.That(f.Initializer, Is.Null);
            Assert.That(f.Condition, Is.Null);
            Assert.That(f.Step, Is.Null);
        }

        [Test]
        public void ForHeaderMaySpanLines()
        {
            ParseClean("for (int i = 0;\n     i < 3;\n     i += 1) {\n}");
        }

        [Test]
        public void Forks()
        {
            Script s = ParseClean("task a = fork Spawn(l, g, 1, 0.5)\nfork { WaitFrame() }\nt = fork F()\nfork G()");
            VariableDeclaration d = (VariableDeclaration)s.Statements[0];
            ForkExpression f = (ForkExpression)d.Initializer;
            Assert.That(f.Call.Name.Text, Is.EqualTo("Spawn"));
            ForkExpression block = (ForkExpression)((ExpressionStatement)s.Statements[1]).Expression;
            Assert.That(block.Body.Statements.Count, Is.EqualTo(1));
            Assert.That(((Assignment)s.Statements[2]).Value, Is.InstanceOf<ForkExpression>());
            Assert.That(((ExpressionStatement)s.Statements[3]).Expression, Is.InstanceOf<ForkExpression>());
        }

        [Test]
        public void HeaderRows()
        {
            Script s = ParseClean("[In]  Vector2 hitDir = (1, 0)\n[In]  IStats  target = @Ref\n[Out] float   damage = 0\n[Out] int n\n\nx = 1");
            Assert.That(s.Header.Count, Is.EqualTo(4));
            Assert.That(s.Header[0].IsOutput, Is.False);
            Assert.That(s.Header[0].TypeName.Text, Is.EqualTo("Vector2"));
            Assert.That(s.Header[0].Name.Text, Is.EqualTo("hitDir"));
            Assert.That(AstPrinter.Print(s.Header[0].Default), Is.EqualTo("[1, 0]"));
            Assert.That(s.Header[1].Default, Is.InstanceOf<RefExpression>());
            Assert.That(s.Header[2].IsOutput, Is.True);
            Assert.That(s.Header[3].Default, Is.Null);
            Assert.That(s.Statements.Count, Is.EqualTo(1));
        }

        [Test]
        public void CommentsBetweenHeaderRows()
        {
            Script s = ParseClean("// inputs\n[In] int a = 1 // first\n// outputs\n[Out] int b = 2\n");
            Assert.That(s.Header.Count, Is.EqualTo(2));
        }

        [Test]
        public void StatementSpans()
        {
            Script s = ParseClean("x = 1\n  if (a) {\n    y = 2\n  }");
            Statement i = s.Statements[1];
            Assert.That(i.Span.Line, Is.EqualTo(2));
            Assert.That(i.Span.Column, Is.EqualTo(3));
            Statement inner = ((IfStatement)i).Branches[0].Body.Statements[0];
            Assert.That(inner.Span.Line, Is.EqualTo(3));
            Assert.That(inner.Span.Column, Is.EqualTo(5));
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
        public void BracesAreRequired()
        {
            Diagnostic d = SingleError("if (a) x = 1");
            Assert.That(d.Message, Does.Contain("braces are always required"));
        }

        [Test]
        public void UnclosedBrace()
        {
            Diagnostic d = SingleError("while (a) {\n x = 1\n");
            Assert.That(d.Message, Does.Contain("never closed"));
            Assert.That(d.Line, Is.EqualTo(1));
            Assert.That(d.Column, Is.EqualTo(11));
        }

        [Test]
        public void StrayCloseBrace()
        {
            Assert.That(SingleError("x = 1\n}\ny = 2").Message, Does.Contain("without a matching '{'"));
        }

        [Test]
        public void ElseWithoutIf()
        {
            Assert.That(SingleError("else { x = 1 }").Message, Does.Contain("'else' without"));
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
        public void IncrementOperatorGetsAHelpfulError()
        {
            Script s = Parse("for (int i = 0; i < 3; i++) {\n}\nn--", out DiagnosticBag d);
            Assert.That(d.Items.Count, Is.EqualTo(2), string.Join("\n", d.Items));
            Assert.That(d.Items[0].Message, Does.Contain("'++' is not supported: write += 1"));
            Assert.That(d.Items[1].Message, Does.Contain("'--' is not supported: write -= 1"));
            // Recovered as i += 1, so the loop is intact.
            Assert.That(((ForStatement)s.Statements[0]).Step, Is.InstanceOf<Assignment>());
            Assert.That(Expr("- -a"), Is.EqualTo("(-(-a))"));
        }

        [Test]
        public void KeywordAsName()
        {
            Assert.That(SingleError("int for = 3").Message, Does.Contain("'for' is a keyword"));
        }

        [Test]
        public void RefOnlyAsWholeDeclarationValue()
        {
            Assert.That(SingleError("Vector3 a = Position(@Ref)").Message, Does.Contain("@Ref can only"));
            Assert.That(SingleError("lamp = @Ref").Message, Does.Contain("@Ref can only"));
        }

        [Test]
        public void ForkOnlyAtStatementLevel()
        {
            Assert.That(SingleError("x = 1 + fork F()").Message, Does.Contain("'fork' must start a statement"));
            Assert.That(SingleError("fork 3").Message, Does.Contain("'fork' needs a function call or a { } block"));
        }

        [Test]
        public void HeaderAfterCode()
        {
            Assert.That(SingleError("x = 1\n[In] int a = 1").Message, Does.Contain("must come before the code"));
        }

        [Test]
        public void BadHeaderKind()
        {
            Assert.That(SingleError("[Inn] int a = 1").Message, Does.Contain("Expected In or Out"));
        }

        [Test]
        public void EmptyParentheses()
        {
            Assert.That(SingleError("x = ()").Message, Does.Contain("Empty"));
        }

        [Test]
        public void BareBlockIsAnError()
        {
            Assert.That(SingleError("{ x = 1 }").Message, Does.Contain("needs 'if', 'while', 'for' or 'fork'"));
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
            Parse("if a > b {\n x = 1\n}", out DiagnosticBag d);
            Assert.That(d.Items.Count, Is.EqualTo(1), string.Join("\n", d.Items));
            Assert.That(d.Items[0].Message, Does.Contain("'(' after 'if'"));
        }
    }
}
