using NUnit.Framework;
using Tiny.Runtime;
using static Tiny.Compiler.Tests.RunUtil;

namespace Tiny.Compiler.Tests
{
    /// <summary>
    /// The TinyMethod fields of the design doc (section 3), run end to end. The doc only gives the
    /// signatures, so the bodies are small plausible scripts for each.
    /// </summary>
    public class DocExampleRunTests
    {
        // TinyMethod<TestTinyLang_Combat, (Vector2 dir, bool crit), float> damageFormula, with the rows of section 4.2.
        const string damageFormula = @"[In]  Vector2 hitDir = (1, 0)
[In]  IStats  target = @Ref
[Out] float   damage = 0

float bonus = X(hitDir) > 0 ? 1.5 : 1
damage = Max(0, Attack(target) * bonus - Armor(target))
if (damage > 40) {
    Log(""big hit"", damage)
}
";

        [Test]
        public void DamageFormula_FromBehind()
        {
            CombatRuntime rt = new CombatRuntime();
            FakeStats target = new FakeStats { attack = 40, armor = 10 };
            MethodResult r = RunOk(damageFormula, rt.lang, new TinyVector2(1, 0), target);
            Assert.That(r.Outputs[0], Is.EqualTo(50f));
            Assert.That(rt.log, Is.EqualTo(new[] { "big hit 50" }));
        }

        [Test]
        public void DamageFormula_FromTheFrontAndArmorCapsAtZero()
        {
            CombatRuntime rt = new CombatRuntime();
            Assert.That(RunOk(damageFormula, rt.lang, new TinyVector2(-1, 0), new FakeStats { attack = 40, armor = 10 }).Outputs[0], Is.EqualTo(30f));
            Assert.That(RunOk(damageFormula, rt.lang, new TinyVector2(-1, 0), new FakeStats { attack = 5, armor = 10 }).Outputs[0], Is.EqualTo(0f));
            Assert.That(rt.log, Is.Empty);
        }

        // TinyMethod<TestTinyLang_Combat, (string name, int count), (bool success, int result)> check
        [Test]
        public void Check()
        {
            const string src = @"[In]  string name = ""aaa""
[In]  int count = 10
[Out] bool success = false
[Out] int result = 0

success = name == ""aaa"" & count > 0
for (int i = 1; i <= count; i += 1) {
    result += i
}
";
            Assert.That(RunOk(src, new CombatRuntime().lang, "aaa", 10).Outputs, Is.EqualTo(new object[] { true, 55 }));
            Assert.That(RunOk(src, new CombatRuntime().lang, "bbb", 3).Outputs, Is.EqualTo(new object[] { false, 6 }));
        }

        // TinyMethod<TestTinyLang_Combat, int, bool> isEven: a single value is one row, named input / result.
        [Test]
        public void IsEven()
        {
            const string src = "[In] int input = 0\n[Out] bool result = false\nresult = input % 2 == 0";
            CompiledScript script = CompileOk(src, new CombatRuntime().lang);
            Assert.That(MethodRunner.Run(script, new object[] { 4 }).Outputs[0], Is.EqualTo(true));
            Assert.That(MethodRunner.Run(script, new object[] { 7 }).Outputs[0], Is.EqualTo(false));
            Assert.That(MethodRunner.Run(script, new object[] { -2 }).Outputs[0], Is.EqualTo(true));
        }

        // TinyMethod<TestTinyLang_Combat, (string name, int count), None> log: an action, no [Out] rows.
        [Test]
        public void LogAction()
        {
            CombatRuntime rt = new CombatRuntime();
            MethodResult r = RunOk("[In] string name = \"\"\n[In] int count = 0\nLog(name, count)", rt.lang, "wave", 3);
            Assert.That(r.Outputs, Is.Empty);
            Assert.That(rt.log, Is.EqualTo(new[] { "wave 3" }));
        }

        // TinyMethod<TestTinyLang_Combat, None, (string name, int count)> getter: no parameters.
        [Test]
        public void Getter()
        {
            const string src = "[Out] string name = \"\"\n[Out] int count = 0\nname = \"wave \" + Round(time / 3, 1)\ncount = 3";
            CombatRuntime rt = new CombatRuntime { time = 10 };
            Assert.That(RunOk(src, rt.lang).Outputs, Is.EqualTo(new object[] { "wave 3.3", 3 }));
        }

        // Section 4.5: the inline value column examples, as a method.
        [Test]
        public void InlineValueExamples()
        {
            const string src = "[Out] string o = \"\"\nint i = 10\nVector3 v = (1, 2, 3)\nstring s = \"Test\"\nfloat f\nfloat t = time * 10\no = i + \" \" + v + \" \" + s + \" \" + f + \" \" + t";
            Assert.That(RunOk(src, new CombatRuntime().lang).Outputs[0], Is.EqualTo("10 (1, 2, 3) Test 0 100"));
        }

        // Inputs left out use the [In] defaults, like the Inspector's ▶.
        [Test]
        public void EditorRunUsesTheDefaults()
        {
            const string src = "[In] string name = \"aaa\"\n[In] int count = 10\n[Out] bool success = false\n[Out] int result = 0\nsuccess = name == \"aaa\"\nresult = count * 2";
            Assert.That(RunOk(src, new CombatRuntime().lang).Outputs, Is.EqualTo(new object[] { true, 20 }));
        }

        // An @Ref [In] row defaults to none, so a host function that needs the object fails cleanly.
        [Test]
        public void EditorRunWithoutATestObject()
        {
            MethodResult r = Run(damageFormula, new CombatRuntime().lang);
            Assert.That(r.Status, Is.EqualTo(ExecutionStatus.Failed));
            Assert.That(r.Error.Message, Does.Contain("'Attack' failed"));
            Assert.That(r.Error.Line, Is.EqualTo(6));
        }
    }
}
