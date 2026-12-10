using System.Linq;
using NUnit.Framework;
using static Tiny.Compiler.Tests.TestUtil;

namespace Tiny.Compiler.Tests
{
    /// <summary>The example scripts of Design/TinyLang_Documentation.md.</summary>
    public class DocExampleTests
    {
        // Section 5.4, verbatim.
        public const string WaveScript = @"[In]  ISpawnPoint left
[In]  ISpawnPoint right
[In]  int waveCount = 3
[In]  bool hardMode = false
[Out] float waveTime = 0
[Out] int spawned = 0

[Ref] IEnemy grunt
[Ref] IEnemy brute
[Ref] ILight alarm
float startTime = time

// Alarm pulses in the background until stopped
task fx = fork
	while (true)
		Flash(alarm, hardMode ? 5 : 2)
		wait Seconds(1.5)

for (int wave = 1; wave <= waveCount; wave++)
	int count = 10 + wave * (hardMode ? 8 : 4)
	float gap = Max(0.2, 1 - wave * 0.15)

	task a = fork
		wait Spawn(left, grunt, count, gap)
	task b = fork
		wait Spawn(right, grunt, count, gap)
	spawned += count * 2

	if (wave == waveCount)
		// Final wave: a brute race on top
		task l = fork
			wait Spawn(left, brute, 2, 1)
		task r = fork
			wait Spawn(right, brute, 2, 1)
		wait any l, r
		Log(""Brute side first: "" + (IsRunning(l) ? ""right"" : ""left""))
		stop l, r
		spawned += 2
	else if (hardMode & wave % 2 == 0)
		wait Spawn(left, brute, 1, 0)      // blocks
		spawned += 1

	wait all a, b
	Log(""Wave "" + wave + "" done at "" + Round(time - startTime, 1) + "" s"")
	wait Seconds(wave < waveCount ? 3 : 0)

stop fx    // ends the endless alarm loop
waveTime = time - startTime
";

        [Test]
        public void WaveScriptCompilesAsACoroutine()
        {
            CompileResult r = Coroutine(WaveScript);
            AssertClean(r);
            Assert.That(r.Inputs.Select(v => v.name), Is.EqualTo(new[] { "left", "right", "waveCount", "hardMode" }));
            Assert.That(r.Outputs.Select(v => v.name), Is.EqualTo(new[] { "waveTime", "spawned" }));
            Assert.That(r.Refs.Select(v => v.name), Is.EqualTo(new[] { "grunt", "brute", "alarm" }));
        }

        [Test]
        public void WaveScriptBindsTheExpectedTypes()
        {
            CompileResult r = Coroutine(WaveScript);
            ForStatement forLoop = r.Script.Statements.OfType<ForStatement>().Single();
            VariableDeclaration count = (VariableDeclaration)forLoop.Body.Statements[0];
            Assert.That(count.Symbol.type, Is.EqualTo(TinyType.@int));
            VariableDeclaration gap = (VariableDeclaration)forLoop.Body.Statements[1];
            CallExpression max = (CallExpression)gap.Initializer;
            Assert.That(max.Function.ToString(), Is.EqualTo("Max(float, float) → float"));

            IfStatement ifStmt = forLoop.Body.Statements.OfType<IfStatement>().Single();
            Assert.That(AstPrinter.Print(ifStmt.Branches[1].Condition), Is.EqualTo("(hardMode & ((wave % 2) == 0))"));
            ExpressionStatement blocking = (ExpressionStatement)ifStmt.Branches[1].Body.Statements[0];
            Assert.That(((CallExpression)blocking.Expression).Function.kind, Is.EqualTo(FunctionKind.Coroutine));

            // wait Seconds(wave < waveCount ? 3 : 0): an int argument converted to float
            CallExpression wait = (CallExpression)((ExpressionStatement)forLoop.Body.Statements.Last()).Expression;
            Assert.That(wait.Arguments[0].Type, Is.EqualTo(TinyType.@int));
            Assert.That(wait.Arguments[0].ConvertedType, Is.EqualTo(TinyType.@float));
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
            AssertClean(Coroutine("[In] IDoor door\nwait Seconds(2)\nwait Frame()\nwait until IsOpen(door)"));
        }

        // Sections 4.2 and 2: the damage formula of a TinyMethod<TestTinyLang_Combat, (Vector2 hitDir, IStats target), float>
        [Test]
        public void DamageFormula()
        {
            const string script = @"[In]  Vector2 hitDir = (1, 0)
[In]  IStats  target
[Out] float   damage = 0

float bonus = hitDir.x > 0 ? 1.5 : 1
damage = Max(0, Attack(target) * bonus - Armor(target))
if (damage > 40)
	Log(""big hit"", damage)
";
            LanguageSchema lang = TestTinyLang_Combat();
            CompileOptions options = new()
            {
                Kind = ScriptKind.Method,
                ExpectedInputs = new[] { lang.FindType("Vector2"), lang.FindType("IStats") },
                ExpectedOutputs = new[] { TinyType.@float },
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
            CompileResult r = Coroutine("int i = 10\nVector3 v = (1, 2, 3)\nstring s = \"Test\"\nfloat f\n[Ref] ILight lamp\nfloat t = time * 10\nLog(s + i + v + f + t)\nFlash(lamp, 1)");
            AssertClean(r);
        }

        // Section 2: shadowing a global
        [Test]
        public void ShadowingTimeIsAnError()
        {
            AssertSingleError(Coroutine("[Ref] ITimeSetting time"), "'time' is already a global of this language");
        }

        // Section 4.4: Restore inserts "[Ref] IWeapon oldWeapon" as the first code line.
        [Test]
        public void RestoredOrphanLineCompiles()
        {
            LanguageSchema lang = LevelLang();
            lang.AddReferenceType("IWeapon");
            CompileResult r = Coroutine("[Ref] IWeapon oldWeapon\nwait Frame()", lang);
            AssertOk(r);
            Assert.That(r.Refs.Single().name, Is.EqualTo("oldWeapon"));
        }

        // Section 2: the calls named in the text
        [Test]
        public void FreeFunctionCalls()
        {
            AssertClean(Coroutine("[In] ILight alarm\n[In] ISpawnPoint left\n[In] IEnemy grunt\nFlash(alarm, 3)\nwait Spawn(left, grunt, 20, 0.5)"));
        }

        // Section 2: Vector2 v = (5, 5.25), Vector3 p = (1, 2, 3), (5) stays a number
        [Test]
        public void VectorLiterals()
        {
            AssertClean(Method("[Out] float o = 0\nVector2 v = (5, 5.25)\nVector3 p = (1, 2, 3)\nint five = (5)\no = v.x + five\nif (p == (1, 2, 3))\n\to += 1"));
        }

        // Section 5.4: wait until fx and wait until a & b read naturally
        [Test]
        public void TaskAsCondition()
        {
            AssertClean(Coroutine("task fx = fork\n\twait Seconds(1)\ntask a = fork\n\twait Frame()\ntask b = fork\n\twait Frame()\nwait until fx\nwait until a & b"));
        }
    }
}
