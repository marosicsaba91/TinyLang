using System.Linq;
using NUnit.Framework;
using static Tiny.Compiler.Tests.TestUtil;

namespace Tiny.Compiler.Tests
{
    /// <summary>The example scripts of Design/TinyLang_Documentation.md.</summary>
    public class DocExampleTests
    {
        // Section 5.4, verbatim.
        public const string WaveScript = @"[In]  ISpawnPoint left = @Ref
[In]  ISpawnPoint right = @Ref
[In]  int waveCount = 3
[In]  bool hardMode = false
[Out] float waveTime = 0
[Out] int spawned = 0

IEnemy grunt = @Ref
IEnemy brute = @Ref
ILight alarm = @Ref
float startTime = time

// Alarm pulses in the background until stopped
task fx = fork {
    while (true) {
        Flash(alarm, hardMode ? 5 : 2)
        WaitSeconds(1.5)
    }
}

for (int wave = 1; wave <= waveCount; wave += 1) {
    int count = 10 + wave * (hardMode ? 8 : 4)
    float gap = Max(0.2, 1 - wave * 0.15)

    task a = fork Spawn(left, grunt, count, gap)
    task b = fork Spawn(right, grunt, count, gap)
    spawned += count * 2

    if (wave == waveCount) {
        // Final wave: a brute race on top
        task l = fork Spawn(left, brute, 2, 1)
        task r = fork Spawn(right, brute, 2, 1)
        WaitAny(l, r)
        Log(""Brute side first: "" + (IsRunning(l) ? ""right"" : ""left""))
        Stop(l, r)
        spawned += 2
    } else if (hardMode & wave % 2 == 0) {
        Spawn(left, brute, 1, 0)      // blocks
        spawned += 1
    }

    WaitAll(a, b)
    Log(""Wave "" + wave + "" done at "" + Round(time - startTime, 1) + "" s"")
    WaitSeconds(wave < waveCount ? 3 : 0)
}

Stop(fx)    // ends the endless alarm loop
waveTime = time - startTime
";

        [Test]
        public void WaveScriptCompilesAsACoroutine()
        {
            CompileResult r = Coroutine(WaveScript);
            AssertClean(r);
            Assert.That(r.Inputs.Select(v => v.Name), Is.EqualTo(new[] { "left", "right", "waveCount", "hardMode" }));
            Assert.That(r.Outputs.Select(v => v.Name), Is.EqualTo(new[] { "waveTime", "spawned" }));
            Assert.That(r.Refs.Select(v => v.Name), Is.EqualTo(new[] { "grunt", "brute", "alarm" }));
        }

        [Test]
        public void WaveScriptBindsTheExpectedTypes()
        {
            CompileResult r = Coroutine(WaveScript);
            ForStatement forLoop = r.Script.Statements.OfType<ForStatement>().Single();
            VariableDeclaration count = (VariableDeclaration)forLoop.Body.Statements[0];
            Assert.That(count.Symbol.Type, Is.EqualTo(TinyType.Int));
            VariableDeclaration gap = (VariableDeclaration)forLoop.Body.Statements[1];
            CallExpression max = (CallExpression)gap.Initializer;
            Assert.That(max.Function.ToString(), Is.EqualTo("Max(float, float) → float"));

            IfStatement ifStmt = forLoop.Body.Statements.OfType<IfStatement>().Single();
            Assert.That(AstPrinter.Print(ifStmt.Branches[1].Condition), Is.EqualTo("(hardMode & ((wave % 2) == 0))"));
            ExpressionStatement blocking = (ExpressionStatement)ifStmt.Branches[1].Body.Statements[0];
            Assert.That(((CallExpression)blocking.Expression).Function.Kind, Is.EqualTo(FunctionKind.Coroutine));

            // WaitSeconds(wave < waveCount ? 3 : 0): an int argument converted to float
            CallExpression wait = (CallExpression)((ExpressionStatement)forLoop.Body.Statements.Last()).Expression;
            Assert.That(wait.Arguments[0].Type, Is.EqualTo(TinyType.Int));
            Assert.That(wait.Arguments[0].ConvertedType, Is.EqualTo(TinyType.Float));
        }

        [Test]
        public void WaveScriptIsACompileErrorInATinyMethod()
        {
            CompileResult r = Method(WaveScript, LevelLang());
            Assert.That(r.Success, Is.False);
            // Every fork, wait and blocking call is flagged; nothing else.
            Assert.That(r.Errors.All(e => e.Message.Contains("only allowed in a TinyCoroutine") || e.Message.Contains("can only be called in a TinyCoroutine")), Is.True, Dump(r));
            // fork fx, fork a, fork b, fork l, fork r, WaitAny, Spawn (blocking), WaitAll, WaitSeconds
            Assert.That(r.Errors.Count(), Is.EqualTo(9), Dump(r));
        }

        // Section 5.1
        [Test]
        public void Waits()
        {
            AssertClean(Coroutine("[In] IDoor door = @Ref\nWaitSeconds(2)\nWaitFrame()\nWaitUntil(IsOpen(door))"));
        }

        // Sections 4.2 and 2: the damage formula of a TinyMethod<TestTinyLang_Combat, (Vector2 hitDir, IStats target), float>
        [Test]
        public void DamageFormula()
        {
            const string script = @"[In]  Vector2 hitDir = (1, 0)
[In]  IStats  target = @Ref
[Out] float   damage = 0

float bonus = X(hitDir) > 0 ? 1.5 : 1
damage = Max(0, Attack(target) * bonus - Armor(target))
if (damage > 40) {
    Log(""big hit"", damage)
}
";
            LanguageSchema lang = TestTinyLang_Combat();
            CompileOptions options = new CompileOptions
            {
                Kind = ScriptKind.Method,
                ExpectedInputs = new[] { TinyType.Vector2, lang.FindType("IStats") },
                ExpectedOutputs = new[] { TinyType.Float },
            };
            AssertClean(TinyCompiler.Compile(script, lang, options));
        }

        // Section 4.1: "✕ Line 2: 'bonus' is used before it is declared"
        [Test]
        public void ErrorPanelExample()
        {
            CompileResult r = Method("float damage = 10\ndamage += bonus\nfloat bonus = 2");
            AssertError(r, "'bonus' is used before it is declared", 2);
        }

        // Section 4.5 table
        [Test]
        public void InlineValueColumnExamples()
        {
            CompileResult r = Coroutine("int i = 10\nVector3 v = (1, 2, 3)\nstring s = \"Test\"\nfloat f\nILight lamp = @Ref\nfloat t = time * 10\nLog(s + i + v + f + t)\nFlash(lamp, 1)");
            AssertClean(r);
        }

        // Section 2: shadowing a global
        [Test]
        public void ShadowingTimeIsAnError()
        {
            AssertSingleError(Coroutine("ITimeSetting time = @Ref"), "'time' is already a global of this language");
        }

        // Section 4.4: Restore inserts "IWeapon oldWeapon = @Ref" as the first code line.
        [Test]
        public void RestoredOrphanLineCompiles()
        {
            LanguageSchema lang = LevelLang();
            lang.AddReferenceType("IWeapon");
            CompileResult r = Coroutine("IWeapon oldWeapon = @Ref\nWaitFrame()", lang);
            AssertOk(r);
            Assert.That(r.Refs.Single().Name, Is.EqualTo("oldWeapon"));
        }

        // Section 2: the calls named in the text
        [Test]
        public void FreeFunctionCalls()
        {
            AssertClean(Coroutine("[In] ILight alarm = @Ref\n[In] ISpawnPoint left = @Ref\n[In] IEnemy grunt = @Ref\nFlash(alarm, 3)\nSpawn(left, grunt, 20, 0.5)"));
        }

        // Section 2: Vector2 v = (5, 5.25), Vector3 p = (1, 2, 3), (5) stays a number
        [Test]
        public void VectorLiterals()
        {
            AssertClean(Method("[Out] float o = 0\nVector2 v = (5, 5.25)\nVector3 p = (1, 2, 3)\nint five = (5)\no = X(v) + five\nif (p == (1, 2, 3)) {\n  o += 1\n}"));
        }

        // Section 5.4: WaitUntil(fx) and WaitUntil(a & b) read naturally
        [Test]
        public void TaskAsCondition()
        {
            AssertClean(Coroutine("task fx = fork WaitSeconds(1)\ntask a = fork WaitFrame()\ntask b = fork WaitFrame()\nWaitUntil(fx)\nWaitUntil(a & b)"));
        }
    }
}
