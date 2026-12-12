using System.Collections.Generic;
using NUnit.Framework;
using Tiny.Runtime;
using static Tiny.Compiler.Tests.RunUtil;

namespace Tiny.Compiler.Tests
{
    public class InterpreterExpressionTests
    {
        // In every case: i3 = 3, i7 = 7, f2 = 2.5, yes = true, no = false.

        [TestCase("1 + 2 * 3", 7)]
        [TestCase("(1 + 2) * 3", 9)]
        [TestCase("10 - 4 - 3", 3)]
        [TestCase("i7 / 2", 3)]
        [TestCase("-i7 / 2", -3)]
        [TestCase("i7 % 3", 1)]
        [TestCase("-i7 % 3", -1)]
        [TestCase("i7 % -3", 1)]
        [TestCase("-i3", -3)]
        [TestCase("- -i3", 3)]
        [TestCase("2147483647 + 1", int.MinValue)]
        [TestCase("Min(i3, i7) + Max(i3, i7)", 10)]
        [TestCase("Clamp(i7, 0, 5)", 5)]
        [TestCase("Clamp(-2, 0, 5)", 0)]
        [TestCase("Clamp(3, 5, 1)", 1)]
        [TestCase("Abs(-4)", 4)]
        [TestCase("Sign(-i7) + Sign(0) + Sign(i3)", 0)]
        [TestCase("Sign(-i7)", -1)]
        [TestCase("yes ? i3 : i7", 3)]
        [TestCase("no ? 1 : no ? 2 : 3", 3)]
        [TestCase("10 + i3 * (yes ? 8 : 4)", 34)]
        [TestCase("2 ^ 10", 1024)]
        [TestCase("i3 ^ 2", 9)]
        [TestCase("-2 ^ 2", 4)]
        [TestCase("-i3 ^ 3", -27)]
        [TestCase("2 * 3 ^ 2", 18)]
        [TestCase("i7 ^ 0", 1)]
        [TestCase("2 ^ 32", 0)]
        [TestCase("2 ^ 3 ^ 2", 512)]
        [TestCase("2 ^ i3", 8)]
        [TestCase("2 ^ -1", 0)]
        [TestCase("3 ^ -3", 0)]
        [TestCase("1 ^ -5", 1)]
        [TestCase("-1 ^ -3", -1)]
        [TestCase("-1 ^ -2", 1)]
        [TestCase("(int)f2", 2)]
        [TestCase("(int)-f2", -2)]
        [TestCase("(int)f2 * 2", 4)]
        [TestCase("(int)(f2 * 2)", 5)]
        [TestCase("Round(f2)", 3)]
        [TestCase("Round(-f2)", -3)]
        [TestCase("Floor(-f2)", -3)]
        [TestCase("Ceil(f2)", 3)]
        public void IntExpressions(string expression, int expected)
        {
            Assert.That(Eval("int", expression), Is.EqualTo(expected));
        }

        [TestCase("f2 * 2", 5f)]
        [TestCase("i7 / 2.0", 3.5f)]
        [TestCase("i7 / 2 + 0.5", 3.5f)]
        [TestCase("1 / 4", 0f)]
        [TestCase("f2 % 1", 0.5f)]
        [TestCase("-f2", -2.5f)]
        [TestCase("i3", 3f)]
        [TestCase("Max(0.2, 1 - i3 * 0.15)", 0.55f)]
        [TestCase("Max(0.2, 1 - 7 * 0.15)", 0.2f)]
        [TestCase("Min(1, f2)", 1f)]
        [TestCase("Clamp(f2, 0, 1)", 1f)]
        [TestCase("Abs(-f2)", 2.5f)]
        [TestCase("Round(2.5, 0)", 3f)]
        [TestCase("Round(-2.5, 0)", -3f)]
        [TestCase("Round(3.14159, 2)", 3.14f)]
        [TestCase("Round(2.675, 2)", 2.68f)]
        [TestCase("Round(1.5, 99)", 1.5f)]
        [TestCase("Round(1.5, -3)", 2f)]
        [TestCase("Sign(-f2)", -1f)]
        [TestCase("Clamp01(f2)", 1f)]
        [TestCase("Clamp01(-f2)", 0f)]
        [TestCase("Sin(0) + Cos(0)", 1f)]
        [TestCase("Tan(PI / 4)", 1f)]
        [TestCase("Pow(2, i3)", 8f)]
        [TestCase("Sqrt(16)", 4f)]
        [TestCase("2 ^ -1.0", 0.5f)]
        [TestCase("(float)2 ^ -1", 0.5f)]
        [TestCase("(float)(2 ^ -1)", 0f)]
        [TestCase("(float)i7 / 2", 3.5f)]
        [TestCase("f2 ^ 2", 6.25f)]
        [TestCase("16 ^ 0.5", 4f)]
        [TestCase("Lerp(0, 10, 0.25)", 2.5f)]
        [TestCase("Lerp(0, 10, 1.5)", 15f)]
        [TestCase("Remap(f2, 0, 5, 10, 20)", 15f)]
        [TestCase("Remap(f2, 1, 1, 10, 20)", 10f)]
        [TestCase("Round(PI, 2)", 3.14f)]
        [TestCase("180 * Deg2Rad", 3.14159265f)]
        [TestCase("PI * Rad2Deg", 180f)]
        [TestCase("Sin(90 * Deg2Rad)", 1f)]
        [TestCase("yes ? 1 : 2.5", 1f)]
        [TestCase("time * 2", 20f)]
        public void FloatExpressions(string expression, float expected)
        {
            Assert.That((float)Eval("float", expression), Is.EqualTo(expected).Within(1e-5f));
        }

        [Test]
        public void FloatDivisionByZeroIsInfinity()
        {
            Assert.That(Eval("float", "f2 / 0"), Is.EqualTo(float.PositiveInfinity));
            Assert.That(float.IsNaN((float)Eval("float", "0.0 / 0")), Is.True);
        }

        [TestCase("1 < 2", true)]
        [TestCase("2 <= 2", true)]
        [TestCase("3 > 3", false)]
        [TestCase("3 >= 3", true)]
        [TestCase("i3 < f2", false)]
        [TestCase("i3 == 3.0", true)]
        [TestCase("i3 != i7", true)]
        [TestCase("\"a\" == \"a\"", true)]
        [TestCase("\"a\" != \"b\"", true)]
        [TestCase("yes == no", false)]
        [TestCase("!yes", false)]
        [TestCase("!no & yes", true)]
        [TestCase("yes & no | yes", true)]
        [TestCase("no | no", false)]
        [TestCase("yes && !no || no", true)]
        [TestCase("i7 % 2 == 1 & i3 % 2 == 1", true)]
        public void BoolExpressions(string expression, bool expected)
        {
            Assert.That(Eval("bool", expression), Is.EqualTo(expected));
        }

        [Test]
        public void VectorEquality()
        {
            Assert.That(Eval("bool", "Vector2Of(1, 2) == (1, 2)", VectorLang()), Is.True);
            Assert.That(Eval("bool", "Vector2Of(1, 2) != (1, 2.5)", VectorLang()), Is.True);
        }

        static LanguageSchema VectorLang()
        {
            LanguageSchema lang = new CombatRuntime().lang;
            lang.AddFunction("Vector2Of", lang.FindType("Vector2"), TinyType.@float, TinyType.@float)
                .Implement(a => new TinyVector2((float)a[0], (float)a[1]));
            return lang;
        }

        [TestCase("\"Wave \" + i3", "Wave 3")]
        [TestCase("\"Wave \" + i3 + \" done at \" + 1.5 + \" s\"", "Wave 3 done at 1.5 s")]
        [TestCase("1 + 2 + \"x\"", "3x")]
        [TestCase("\"x\" + 1 + 2", "x12")]
        [TestCase("\"\" + yes + \"/\" + no", "true/false")]
        [TestCase("\"\" + 0.1", "0.1")]
        [TestCase("\"\" + 1 / 3.0", "0.3333333")]
        [TestCase("\"\" + -0.0", "0")]
        [TestCase("\"\" + 2.0", "2")]
        [TestCase("\"a\\\"b\"", "a\"b")]
        [TestCase("yes ? \"right\" : \"left\"", "right")]
        [TestCase("\"t: \" + time", "t: 10")]
        public void StringExpressions(string expression, string expected)
        {
            Assert.That(Eval("string", expression), Is.EqualTo(expected));
        }

        [Test]
        public void VectorsInText()
        {
            string s = (string)RunOk("[Out] string o = \"\"\nVector2 v = (1, 2.5)\nVector3 p = (1, -2, 0.5)\no = \"\" + v + \" \" + p", new CombatRuntime().lang).outputs[0];
            Assert.That(s, Is.EqualTo("(1, 2.5) (1, -2, 0.5)"));
        }

        [Test]
        public void VectorLiterals()
        {
            MethodResult r = RunOk("[Out] Vector2 a = (0, 0)\n[Out] Vector3 b = (0, 0, 0)\na = (5, 5.25)\nb = (1, 2, 3)", new CombatRuntime().lang);
            Assert.That(r.outputs[0], Is.EqualTo(new TinyVector2(5, 5.25f)));
            Assert.That(r.outputs[1], Is.EqualTo(new TinyVector3(1, 2, 3)));
        }

        [Test]
        public void ShortCircuit()
        {
            List<string> calls = new();
            LanguageSchema lang = new CombatRuntime().lang;
            lang.AddFunction("T", TinyType.@bool, TinyType.@string).Implement(a => { calls.Add((string)a[0]); return true; });
            lang.AddFunction("F", TinyType.@bool, TinyType.@string).Implement(a => { calls.Add((string)a[0]); return false; });
            RunOk("[Out] bool o = false\no = F(\"a\") & T(\"b\")\no = T(\"c\") | F(\"d\")\no = T(\"e\") && F(\"f\")", lang);
            Assert.That(calls, Is.EqualTo(new[] { "a", "c", "e", "f" }));
        }

        [Test]
        public void ArgumentsEvaluateLeftToRight()
        {
            List<string> calls = new();
            LanguageSchema lang = new CombatRuntime().lang;
            lang.AddFunction("N", TinyType.@int, TinyType.@string).Implement(a => { calls.Add((string)a[0]); return calls.Count; });
            MethodResult r = RunOk("[Out] int o = 0\no = Max(N(\"a\"), N(\"b\")) * 10 + N(\"c\")", lang);
            Assert.That(calls, Is.EqualTo(new[] { "a", "b", "c" }));
            Assert.That(r.outputs[0], Is.EqualTo(23));
        }

        [Test]
        public void ConditionalEvaluatesOnlyOneSide()
        {
            List<string> calls = new();
            LanguageSchema lang = new CombatRuntime().lang;
            lang.AddFunction("N", TinyType.@int, TinyType.@string).Implement(a => { calls.Add((string)a[0]); return 1; });
            RunOk("[In] bool c = true\n[Out] int o = 0\no = c ? N(\"yes\") : N(\"no\")", lang);
            Assert.That(calls, Is.EqualTo(new[] { "yes" }));
        }

        [Test]
        public void IntDivisionByZeroIsARuntimeError()
        {
            MethodResult r = Run("[In] int d = 0\n[Out] int o = 5\no = 10 / d", new CombatRuntime().lang);
            Assert.That(r.status, Is.EqualTo(ExecutionStatus.Failed));
            Assert.That(r.error.message, Does.Contain("Division by zero"));
            Assert.That(r.error.Line, Is.EqualTo(3));
            Assert.That(r.error.span.Column, Is.EqualTo(8));
            Assert.That(r.outputs[0], Is.EqualTo(5)); // unchanged at the moment of the error

            Assert.That(Run("[In] int d = 0\n[Out] int o = 5\no = 10 % d", new CombatRuntime().lang).error.message, Does.Contain("Division by zero"));
            Assert.That(Run("[In] int d = 0\n[Out] int o = 5\no /= d", new CombatRuntime().lang).error.message, Does.Contain("Division by zero"));
        }

        [Test]
        public void IntMinValueEdgeCases()
        {
            Assert.That(Eval("int", "(-2147483647 - 1) / -1"), Is.EqualTo(int.MinValue));
            Assert.That(Eval("int", "(-2147483647 - 1) % -1"), Is.EqualTo(0));
            Assert.That(Eval("int", "Abs(-2147483647 - 1)"), Is.EqualTo(int.MaxValue));
        }

        [Test]
        public void RegisteredOperatorsAndConstructors()
        {
            LanguageSchema lang = new CombatRuntime().lang;
            TinyType v2 = lang.FindType("Vector2");
            lang.AddOperator(BinaryOperator.Add, v2, v2, v2).Implement(a =>
            {
                TinyVector2 x = (TinyVector2)a[0];
                TinyVector2 y = (TinyVector2)a[1];
                return new TinyVector2(x.x + y.x, x.y + y.y);
            });
            lang.AddOperator(BinaryOperator.Multiply, v2, TinyType.@float, v2).Implement(a =>
            {
                TinyVector2 x = (TinyVector2)a[0];
                return new TinyVector2(x.x * (float)a[1], x.y * (float)a[1]);
            });
            lang.AddOperator(UnaryOperator.Negate, v2, v2).Implement(a =>
            {
                TinyVector2 x = (TinyVector2)a[0];
                return new TinyVector2(-x.x, -x.y);
            });
            TinyType color = lang.AddValueType("Color", typeof(string));
            color.defaultValue = "black";
            lang.AddConstructor(color, TinyType.@float, TinyType.@float, TinyType.@float)
                .Implement(a => $"rgb({ValueText.Float((float)a[0])},{ValueText.Float((float)a[1])},{ValueText.Float((float)a[2])})");

            MethodResult r = RunOk("[In] Vector2 a = (1, 2)\n[Out] Vector2 o = (0, 0)\n[Out] string c = \"\"\no = -(a + (1, 1)) * 2\no += (0.5, 0.5)\nColor col\nc = \"\" + col\ncol = (1, 0.5, 0)\nc += \" \" + col", lang);
            Assert.That(r.outputs[0], Is.EqualTo(new TinyVector2(-3.5f, -5.5f)));
            Assert.That(r.outputs[1], Is.EqualTo("black rgb(1,0.5,0)"));
        }

        [Test]
        public void RegisteredCasts()
        {
            LanguageSchema lang = new CombatRuntime().lang;
            TinyType v2 = lang.FindType("Vector2"), v3 = lang.FindType("Vector3");
            lang.AddCast(v3, v2, false).Implement(a => new TinyVector2(((TinyVector3)a[0]).x, ((TinyVector3)a[0]).y));
            lang.AddCast(v2, v3, true).Implement(a => new TinyVector3(((TinyVector2)a[0]).x, ((TinyVector2)a[0]).y, 0));
            lang.AddOperator(UnaryOperator.Negate, v2, v2).Implement(a => new TinyVector2(-((TinyVector2)a[0]).x, -((TinyVector2)a[0]).y));

            MethodResult r = RunOk("[Out] Vector2 o = (0, 0)\n[Out] Vector3 p = (0, 0, 0)\nVector3 a = (1, 2, 3)\no = (Vector2) a\np = o\np = (Vector3) -(Vector2)(5, 6)", lang);
            Assert.That(r.outputs[0], Is.EqualTo(new TinyVector2(1, 2)));
            Assert.That(r.outputs[1], Is.EqualTo(new TinyVector3(-5, -6, 0)));

            Assert.That(CompileErrors("[Out] Vector2 o = (0, 0)\nVector3 a = (1, 2, 3)\no = a", lang), Does.Contain("Cannot convert Vector3 to Vector2"));
            Assert.That(CompileErrors("[Out] int o = 0\nVector3 a = (1, 2, 3)\no = (int) a", lang), Does.Contain("Can't cast a Vector3 to int"));
        }

        static string CompileErrors(string source, LanguageSchema lang)
        {
            CompiledScript.Compile(source, lang, new() { WarnUnusedVariables = false }, out CompileResult r);
            return TestUtil.Dump(r);
        }

        [Test]
        public void RegisteredEqualityWinsOverTheBuiltIn()
        {
            LanguageSchema lang = new CombatRuntime().lang;
            TinyType v2 = lang.FindType("Vector2");
            lang.AddOperator(BinaryOperator.Equal, v2, v2, TinyType.@bool).Implement(a =>
                System.MathF.Abs(((TinyVector2)a[0]).x - ((TinyVector2)a[1]).x) < 0.01f);

            MethodResult r = RunOk("[In] Vector2 a = (1, 2)\n[Out] bool same = a == (1.001, 5)\n[Out] bool differs = a != (1.001, 5)", lang);
            Assert.That(r.outputs[0], Is.True);
            Assert.That(r.outputs[1], Is.True);
        }

        [Test]
        public void ReferenceValues()
        {
            CombatRuntime rt = new();
            FakeStats target = new()
	            { attack = 50, armor = 10 };
            MethodResult r = RunOk("[In] IStats target\n[Out] float o = 0\n[Out] string s = \"\"\no = Attack(target) - Armor(target)\nPush(target, (1, 0))\ns = \"\" + target", rt.lang, target);
            Assert.That(r.outputs[0], Is.EqualTo(40f));
            Assert.That(r.outputs[1], Is.EqualTo("Stats"));
            Assert.That(target.pushes, Is.EqualTo(new[] { new TinyVector2(1, 0) }));
        }

        [Test]
        public void NoneReference()
        {
            CombatRuntime rt = new();
            MethodResult r = RunOk("[In] IStats target\n[Out] string s = \"\"\n[Out] bool same = false\ns = \"\" + target\nsame = target == target", rt.lang);
            Assert.That(r.outputs[0], Is.EqualTo("none"));
            Assert.That(r.outputs[1], Is.EqualTo(true));
        }

        [Test]
        public void HostExceptionsBecomeRuntimeErrors()
        {
            CombatRuntime rt = new();
            // Attack(null) throws a NullReferenceException inside the host lambda.
            MethodResult r = Run("[In] IStats target\n[Out] float o = 0\no = Attack(target)", rt.lang);
            Assert.That(r.status, Is.EqualTo(ExecutionStatus.Failed));
            Assert.That(r.error.message, Does.Contain("'Attack' failed"));
            Assert.That(r.error.Line, Is.EqualTo(3));
            Assert.That(r.error.span.Column, Is.EqualTo(5));
        }

        [Test]
        public void MissingImplementationIsARuntimeError()
        {
            LanguageSchema lang = new CombatRuntime().lang;
            lang.AddFunction("Nope", TinyType.@int);
            MethodResult r = Run("[Out] int o = 0\no = Nope()", lang);
            Assert.That(r.error.message, Does.Contain("'Nope' has no implementation"));
        }

        [Test]
        public void HostReturningTheWrongTypeIsARuntimeError()
        {
            LanguageSchema lang = new CombatRuntime().lang;
            lang.AddFunction("Bad", TinyType.@int).Implement(a => "text");
            Assert.That(Run("[Out] int o = 0\no = Bad()", lang).error.message, Does.Contain("'Bad' returned String instead of int"));
        }

        [Test]
        public void HostIntResultIsWidenedForFloatFunctions()
        {
            LanguageSchema lang = new CombatRuntime().lang;
            lang.AddFunction("Three", TinyType.@float).Implement(a => 3);
            Assert.That(RunOk("[Out] float o = 0\no = Three() / 2", lang).outputs[0], Is.EqualTo(1.5f));
        }

        [Test]
        public void DefaultTaskIsFinished()
        {
            MethodResult r = RunOk("[Out] bool running = true\n[Out] float p = 0\n[Out] bool done = false\n[Out] string s = \"\"\ntask t\nrunning = IsRunning(t)\np = Progress(t)\ndone = t\nstop t\ns = \"t: \" + t", new CombatRuntime().lang);
            Assert.That(r.outputs, Is.EqualTo(new object[] { false, 1f, true, "t: finished" }));
        }
    }
}
