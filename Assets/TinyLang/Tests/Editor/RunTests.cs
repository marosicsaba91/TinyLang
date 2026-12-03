using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tiny.Runtime;

namespace Tiny.Compiler.Tests
{
    /// <summary>
    /// TinyLang code run through <see cref="MethodRunner.Run(LanguageSchema, string, Dictionary{string, object}, ExecutionOptions)"/>:
    /// the source next to each test, variables in and out by name. No engine, no component.
    /// </summary>
    public class RunTests
    {
        static Dictionary<string, object> Run(string code, Dictionary<string, object> variables, LanguageSchema lang = null)
        {
            MethodRunner.Run(lang ?? new CombatRuntime().lang, code, variables);
            return variables;
        }

        static object RunOne(string code, string name, object value, string output = "o") =>
            Run(code, new Dictionary<string, object> { [name] = value })[output];

        // ---- Math ---------------------------------------------------------------------------

        [TestCase("[In] int a = 0\n[In] int b = 0\n[Out] int o = 0\no = a + b * 2", 3, 4, 11)]
        [TestCase("[In] int a = 0\n[In] int b = 0\n[Out] int o = 0\no = (a + b) * 2", 3, 4, 14)]
        [TestCase("[In] int a = 0\n[In] int b = 0\n[Out] int o = 0\no = a / b", 7, 2, 3)]
        [TestCase("[In] int a = 0\n[In] int b = 0\n[Out] int o = 0\no = a % b", 7, 3, 1)]
        [TestCase("[In] int a = 0\n[In] int b = 0\n[Out] int o = 0\no = -a - b", 3, 4, -7)]
        [TestCase("[In] int a = 0\n[In] int b = 0\n[Out] int o = 0\no = Max(a, b) - Min(a, b)", 3, 9, 6)]
        public void IntMath(string code, int a, int b, int expected)
        {
            Assert.That(Run(code, new Dictionary<string, object> { ["a"] = a, ["b"] = b })["o"], Is.EqualTo(expected));
        }

        [TestCase("[In] float x = 0\n[Out] float o = 0\no = x * 1.5", 2f, 3f)]
        [TestCase("[In] float x = 0\n[Out] float o = 0\no = x / 4", 1f, 0.25f)]
        [TestCase("[In] float x = 0\n[Out] float o = 0\no = Clamp(x, 0, 1)", 7.5f, 1f)]
        [TestCase("[In] float x = 0\n[Out] float o = 0\no = Abs(x) + 0.5", -2f, 2.5f)]
        public void FloatMath(string code, float x, float expected)
        {
            Assert.That((float)RunOne(code, "x", x), Is.EqualTo(expected).Within(1e-5f));
        }

        [Test]
        public void IntPassedToAFloatInputIsWidened()
        {
            Assert.That(RunOne("[In] float x = 0\n[Out] float o = 0\no = x / 2", "x", 3), Is.EqualTo(1.5f));
        }

        [Test]
        public void VectorMath()
        {
            const string code = "[In] Vector2 v = (0, 0)\n[Out] float o = 0\no = X(v) * 10 + Y(v)";
            Assert.That(RunOne(code, "v", new TinyVector2(3, 4)), Is.EqualTo(34f));
        }

        // ---- Loops --------------------------------------------------------------------------

        [TestCase(1, 1)]
        [TestCase(4, 10)]
        [TestCase(10, 55)]
        [TestCase(0, 0)]
        public void ForLoopSums(int n, int expected)
        {
            const string code = @"[In]  int n = 0
[Out] int sum = 0
for (int i = 1; i <= n; i += 1) {
    sum += i
}";
            Assert.That(RunOne(code, "n", n, "sum"), Is.EqualTo(expected));
        }

        [TestCase(1, 0)]
        [TestCase(8, 3)]
        [TestCase(1000, 9)]
        public void WhileLoopHalves(int n, int expectedSteps)
        {
            const string code = @"[In]  int n = 1
[Out] int steps = 0
int x = n
while (x > 1) {
    x = x / 2
    steps += 1
}";
            Assert.That(RunOne(code, "n", n, "steps"), Is.EqualTo(expectedSteps));
        }

        [Test]
        public void NestedLoops()
        {
            const string code = @"[In]  int rows = 0
[In]  int cols = 0
[Out] int cells = 0
for (int r = 0; r < rows; r += 1) {
    for (int c = 0; c < cols; c += 1) {
        cells += 1
    }
}";
            Assert.That(Run(code, new Dictionary<string, object> { ["rows"] = 3, ["cols"] = 4 })["cells"], Is.EqualTo(12));
        }

        [Test]
        public void EndlessLoopIsStopped()
        {
            InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => Run("[Out] int o = 0\nwhile (true) {\n  o += 1\n}", new Dictionary<string, object>()));
            Assert.That(e.Message, Does.Contain("Stopped after"));
        }

        // ---- Selections ---------------------------------------------------------------------

        [TestCase(-5, "negative")]
        [TestCase(0, "zero")]
        [TestCase(3, "small")]
        [TestCase(10, "big")]
        public void IfElseChain(int n, string expected)
        {
            const string code = @"[In]  int n = 0
[Out] string o = """"
if (n < 0) {
    o = ""negative""
} else if (n == 0) {
    o = ""zero""
} else if (n < 10) {
    o = ""small""
} else {
    o = ""big""
}";
            Assert.That(RunOne(code, "n", n), Is.EqualTo(expected));
        }

        [TestCase(4, true)]
        [TestCase(7, false)]
        [TestCase(-2, true)]
        public void IsEven(int n, bool expected)
        {
            Assert.That(RunOne("[In] int n = 0\n[Out] bool o = false\no = n % 2 == 0", "n", n), Is.EqualTo(expected));
        }

        [TestCase(true, 2.5f)]
        [TestCase(false, 1f)]
        public void TernaryAndSelect(bool crit, float expected)
        {
            Dictionary<string, object> vars = new Dictionary<string, object> { ["crit"] = crit };
            Run("[In] bool crit = false\n[Out] float a = 0\n[Out] float b = 0\na = crit ? 2.5 : 1\nb = Select(crit, 2.5, 1)", vars);
            Assert.That(vars["a"], Is.EqualTo(expected));
            Assert.That(vars["b"], Is.EqualTo(expected));
        }

        // ---- Inputs and outputs -------------------------------------------------------------

        [Test]
        public void SeveralOutputsAreWrittenBackIntoTheSameDictionary()
        {
            const string code = 
                @"[In]  string name = """"
                [In]  int count = 0
                [Out] bool success = false
                [Out] int result = 0
                success = name == ""aaa"" & count > 0
                for (int i = 1; i <= count; i += 1) {
                    result += i
                }";
            
            Dictionary<string, object> vars = new() { ["name"] = "aaa", ["count"] = 10 };
            Dictionary<string, object> same = Run(code, vars);
            
            Assert.That(same, Is.SameAs(vars));
            Assert.That(vars["success"], Is.EqualTo(true));
            Assert.That(vars["result"], Is.EqualTo(55));
            Assert.That(vars["name"], Is.EqualTo("aaa"));
            Assert.That(vars["count"], Is.EqualTo(10));
        }

        [Test]
        public void NoInputsAndNoOutputs()
        {
            CombatRuntime rt = new CombatRuntime();
            Run("[Out] string label = \"\"\nlabel = \"sum\"", new(), rt.lang);
            Run("Log(\"wave\", 3)", new(), rt.lang);
            Assert.That(rt.log, Is.EqualTo(new[] { "wave 3" }));
        }

        [Test]
        public void AnOutputOverwritesAnExistingEntry()
        {
            Dictionary<string, object> vars = new() { ["o"] = 99 };
            Run("[Out] int o = 0\no = 1", vars);
            Assert.That(vars["o"], Is.EqualTo(1));
        }

        [Test]
        public void ExtraKeysAreIgnoredAndKept()
        {
            Dictionary<string, object> vars = new()
                { ["n"] = 2, ["unused"] = "anything" };
            Run("[In] int n = 0\n[Out] int o = 0\no = n * n", vars);
            Assert.That(vars["o"], Is.EqualTo(4));
            Assert.That(vars["unused"], Is.EqualTo("anything"));
        }

        [Test]
        public void RowDefaultsAreNotUsedForMissingInputs()
        {
            ArgumentException e = Assert.Throws<ArgumentException>(() => Run("[In] int n = 5\n[Out] int o = 0\no = n", new()));
            Assert.That(e.Message, Is.EqualTo("Missing variable 'n' (int)"));
        }

        [Test]
        public void MissingInputIsAnError()
        {
            Dictionary<string, object> vars = new Dictionary<string, object> { ["a"] = 1 };
            ArgumentException e = Assert.Throws<ArgumentException>(() => Run("[In] int a = 0\n[In] float b = 0\n[Out] float o = 0\no = a + b", vars));
            Assert.That(e.Message, Is.EqualTo("Missing variable 'b' (float)"));
            Assert.That(vars.ContainsKey("o"), Is.False);
        }

        [TestCase("[In] int n = 0\n[Out] int o = 0\no = n", "n", 1.5f, "'n' expects int, got Single")]
        [TestCase("[In] bool b = false\n[Out] bool o = false\no = b", "b", 1, "'b' expects bool, got Int32")]
        [TestCase("[In] string s = \"\"\n[Out] string o = \"\"\no = s", "s", 3, "'s' expects string, got Int32")]
        [TestCase("[In] Vector2 v = (0, 0)\n[Out] float o = 0\no = X(v)", "v", 2f, "'v' expects Vector2, got Single")]
        public void TypeMismatchIsAnError(string code, string name, object value, string message)
        {
            ArgumentException e = Assert.Throws<ArgumentException>(() => RunOne(code, name, value));
            Assert.That(e.Message, Is.EqualTo(message));
        }

        // ---- References ---------------------------------------------------------------------

        const string damageFormula = 
            @"[In]  Vector2 hitDir = (1, 0)
            [In]  IStats  target = @Ref
            [Out] float   damage = 0
            float bonus = X(hitDir) > 0 ? 1.5 : 1
            damage = Max(0, Attack(target) * bonus - Armor(target))";

        [TestCase(1, 40, 10, 50)]
        [TestCase(-1, 40, 10, 30)]
        [TestCase(-1, 5, 10, 0)]
        public void ReferenceInput(float dirX, float attack, float armor, float expected)
        {
            Dictionary<string, object> vars = new Dictionary<string, object>
            {
                ["hitDir"] = new TinyVector2(dirX, 0),
                ["target"] = new FakeStats { attack = attack, armor = armor },
            };
            Assert.That(Run(damageFormula, vars)["damage"], Is.EqualTo(expected));
        }

        [Test]
        public void RefInTheCodeIsAPlainVariable()
        {
            const string code = "[Out] float o = 0\nIStats stats = @Ref\no = Attack(stats) - Armor(stats)";
            Assert.That(RunOne(code, "stats", new FakeStats { attack = 40, armor = 8 }), Is.EqualTo(32f));
        }

        [Test]
        public void MissingRefIsAnError()
        {
            const string code = "[Out] float o = 0\nIStats stats = @Ref\no = Attack(stats)";
            ArgumentException e = Assert.Throws<ArgumentException>(() => Run(code, new Dictionary<string, object>()));
            Assert.That(e.Message, Is.EqualTo("Missing variable 'stats' (IStats)"));
        }

        [Test]
        public void ReferenceOfTheWrongTypeIsAnError()
        {
            ArgumentException e = Assert.Throws<ArgumentException>(() =>
                Run(damageFormula, new Dictionary<string, object> { ["hitDir"] = new TinyVector2(1, 0), ["target"] = new NotStats() }));
            Assert.That(e.Message, Is.EqualTo("'target' expects IStats, got NotStats"));

            const string code = "[Out] float o = 0\nIStats stats = @Ref\no = Attack(stats)";
            e = Assert.Throws<ArgumentException>(() => RunOne(code, "stats", "a string"));
            Assert.That(e.Message, Is.EqualTo("'stats' expects IStats, got String"));
        }

        [Test]
        public void NullReferenceIsNone()
        {
            const string code = "[In] IStats target = @Ref\n[Out] int o = 0\no = 1";
            Assert.That(RunOne(code, "target", null), Is.EqualTo(1));
        }

        sealed class NotStats { }

        // ---- Failures -----------------------------------------------------------------------

        [Test]
        public void CompileErrorThrows()
        {
            InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => Run("[Out] int o = 0\no = nope", new Dictionary<string, object>()));
            Assert.That(e.Message, Does.Contain("error 2:"));
            Assert.That(e.Message, Does.Contain("Unknown name 'nope'"));
        }

        [Test]
        public void RuntimeErrorThrowsAndWritesNoOutputs()
        {
            Dictionary<string, object> vars = new Dictionary<string, object> { ["n"] = 0 };
            InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => Run("[In] int n = 0\n[Out] int o = 0\no = 1\no = 10 / n", vars));
            Assert.That(e.Message, Does.Contain("runtime error 4:"));
            Assert.That(e.Message, Does.Contain("Division by zero"));
            Assert.That(vars.ContainsKey("o"), Is.False);
        }

        [Test]
        public void WaitsAreNotAllowedInRun()
        {
            InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => Run("WaitSeconds(1)", new Dictionary<string, object>()));
            Assert.That(e.Message, Does.Contain("compile error"));
        }

        [Test]
        public void NullArgumentsThrow()
        {
            Assert.Throws<ArgumentNullException>(() => MethodRunner.Run(new CombatRuntime().lang, "", null));
            Assert.Throws<ArgumentNullException>(() => MethodRunner.Run(null, "", new Dictionary<string, object>()));
        }
    }
}
