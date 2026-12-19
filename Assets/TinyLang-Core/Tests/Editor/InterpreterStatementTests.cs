using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Tiny.Runtime;
using static Tiny.Compiler.Tests.RunUtil;

namespace Tiny.Compiler.Tests
{
    public class InterpreterStatementTests
    {
        static LanguageSchema Lang() => new CombatRuntime().lang;

        static object[] Outputs(string source, params object[] inputs) => RunOk(source, Lang(), inputs).outputs;

        // ---- Control flow -------------------------------------------------------------------

        [TestCase(-5, "negative")]
        [TestCase(0, "zero")]
        [TestCase(3, "small")]
        [TestCase(50, "big")]
        public void IfElseIfElse(int n, string expected)
        {
            const string src = "in int n = 0\nout string o = \"\"\nif (n < 0)\n\to = \"negative\"\nelse if (n == 0)\n\to = \"zero\"\nelse if (n < 10)\n\to = \"small\"\nelse\n\to = \"big\"";
            Assert.That(Outputs(src, n)[0], Is.EqualTo(expected));
        }

        [Test]
        public void AStatementGoesOnOverLinesOneTabDeeper()
        {
            const string src = "out string o\nint runLimit = 5\nint other = 7\n" +
                               "bool both = runLimit > 0 &\n\tother > 0\nif (both)\n" +
                               "\to = alloc \"Run to the blue marker in \" +\n\t\trunLimit + \" seconds. \" +\n\t\tother\n" +
                               "o += alloc \"!\"";
            Assert.That(Outputs(src)[0], Is.EqualTo("Run to the blue marker in 5 seconds. 7!"));
        }

        [Test]
        public void ReturnEndsTheRunAndKeepsTheOutputs()
        {
            const string src = "in int n = 0\nout int o = 1\nfor (int i = 0; i < 10; i++)\n\tif (i == n)\n\t\treturn\n\to += 1\no = -1";
            Assert.That(Outputs(src, 3)[0], Is.EqualTo(4));
            Assert.That(Outputs(src, 20)[0], Is.EqualTo(-1));
        }

        [Test]
        public void ReturnWithAValueSetsTheOnlyOutRow()
        {
            const string src = "in int n = 0\nout float o = -1\nif (n < 0) return 0\nfor (int i = 0; i < 10; i++)\n\tif (i == n)\n\t\treturn i * 2\no = 100";
            Assert.That(Outputs(src, -3)[0], Is.EqualTo(0f));
            Assert.That(Outputs(src, 4)[0], Is.EqualTo(8f));
            Assert.That(Outputs(src, 20)[0], Is.EqualTo(100f));
            // The out row may stand below the return.
            Assert.That(Outputs("return alloc \"a\" + 1\nout string s")[0], Is.EqualTo("a1"));
        }

        static CompileOptions Signature(params TinyType[] outputs) => new() { expectedInputs = [TinyType.@int], expectedOutputs = outputs };

        [Test]
        public void ReturnWithAValueNeedsNoOutRowWhenCSharpHasOneOutput()
        {
            const string src = "in int n\nif (n < 0) return 0\nreturn n * 1.5";
            CompiledScript script = CompiledScript.Compile(src, Lang(), Signature(TinyType.@float), out CompileResult r);
            TestUtil.AssertOk(r);
            Assert.That(r.Outputs.Single().name, Is.EqualTo("result"));
            Assert.That(MethodRunner.Run(script, new object[] { 4 }).outputs, Is.EqualTo(new object[] { 6f }));
            Assert.That(MethodRunner.Run(script, new object[] { -4 }).outputs, Is.EqualTo(new object[] { 0f }));
            // The C# type rules, not the value's.
            TestUtil.AssertError(TinyCompiler.Compile("in int n\nreturn \"x\"", Lang(), Signature(TinyType.@int)), "", 2);
        }

        [TestCase("in int a\nreturn a", "a C# signature with one output")]
        [TestCase("out int a\nout int b\nreturn 1", "only with one output")]
        [TestCase("out int a\nreturn \"x\"", "")]
        [TestCase("out string s\nreturn \"a\" + 1", "alloc")]
        public void ReturnWithAValueErrors(string src, string fragment)
        {
            TestUtil.AssertError(TestUtil.Method(src), fragment, src.Split('\n').Length);
        }

        [TestCase("in int n\nreturn 1", "the C# signature has 0")]
        [TestCase("in int n\nreturn 1", "the C# signature has 2", true)]
        public void ReturnWithAValueNeedsExactlyOneCSharpOutput(string src, string fragment, bool two = false)
        {
            CompileOptions options = two ? Signature(TinyType.@int, TinyType.@int) : Signature();
            TestUtil.AssertError(TinyCompiler.Compile(src, Lang(), options), fragment, 2);
        }

        [Test]
        public void BreakLeavesTheInnermostLoop()
        {
            Assert.That(Outputs("out int o = 0\nwhile (true)\n\to++\n\tif (o == 4)\n\t\tbreak")[0], Is.EqualTo(4));
            Assert.That(Outputs("out int o = 0\nfor (int i = 0; i < 10; i++)\n\tif (i == 3) break\n\to += 10")[0], Is.EqualTo(30));
            Assert.That(Outputs("out int o = 0\nlist<int> l = alloc [5, 6, 7]\nfor (int x in l)\n\tif (x == 7) break\n\to += x")[0], Is.EqualTo(11));
            // Only the inner loop ends: the outer one goes on.
            Assert.That(Outputs("out int o = 0\nfor (int i = 0; i < 3; i++)\n\tfor (int j = 0; j < 10; j++)\n\t\tif (j == 2) break\n\t\to++")[0], Is.EqualTo(6));
        }

        [Test]
        public void ContinueGoesToTheNextRound()
        {
            // A for runs its step after continue.
            Assert.That(Outputs("out int o = 0\nfor (int i = 0; i < 6; i++)\n\tif (i % 2 == 0) continue\n\to += i")[0], Is.EqualTo(9));
            Assert.That(Outputs("out int o = 0\nint i = 0\nwhile (i < 6)\n\ti++\n\tif (i == 2)\n\t\tcontinue\n\to += i")[0], Is.EqualTo(19));
            Assert.That(Outputs("out int o = 0\nlist<int> l = alloc [1, 2, 3]\nfor (int x in l)\n\tif (x == 2)\n\t\tcontinue\n\to += x")[0], Is.EqualTo(4));
        }

        [Test]
        public void OneLineIfWithReturnBreakOrContinue()
        {
            const string src = "in int n = 0\nout int o = 0\nif (n < 0) return\nelse if (n == 0) return\no = n";
            Assert.That(Outputs(src, -1)[0], Is.EqualTo(0));
            Assert.That(Outputs(src, 5)[0], Is.EqualTo(5));
            Assert.That(Outputs("out int o = 0\nloop\n\to++\n\tif (o < 3) continue\n\telse break")[0], Is.EqualTo(3));
        }

        [Test]
        public void IfWithoutElseDoesNothingWhenFalse()
        {
            Assert.That(Outputs("out int o = 1\nif (false)\n\to = 2")[0], Is.EqualTo(1));
        }

        [Test]
        public void While()
        {
            Assert.That(Outputs("in int n = 10\nout int sum = 0\nint i = 1\nwhile (i <= n)\n\tsum += i\n\ti += 1", 10)[0], Is.EqualTo(55));
            Assert.That(Outputs("out int o = 7\nwhile (false)\n\to = 0")[0], Is.EqualTo(7));
        }

        [Test]
        public void For()
        {
            Assert.That(Outputs("in int n = 5\nout int f = 1\nfor (int i = 1; i <= n; i += 1)\n\tf *= i", 5)[0], Is.EqualTo(120));
        }

        [Test]
        public void ForWithEmptyPartsAndOuterCounter()
        {
            Assert.That(Outputs("out int o = 0\nint i = 0\nfor (; i < 4;)\n\ti += 1\n\to += 10")[0], Is.EqualTo(40));
            Assert.That(Outputs("out int o = 0\nfor (o = 3; o < 100; o *= 2)\n\to += 0")[0], Is.EqualTo(192));
        }

        [Test]
        public void PowerAssignment()
        {
            Assert.That(Outputs("out int a = 2\na ^= 10")[0], Is.EqualTo(1024));
            Assert.That(Outputs("out float f = 2\nf ^= -1")[0], Is.EqualTo(0.5f));
            Assert.That(Outputs("out int a = 2\na ^= -1")[0], Is.EqualTo(0));
        }

        [Test]
        public void NestedLoops()
        {
            const string src = "out int pairs = 0\nout string s = \"\"\nfor (int a = 0; a < 3; a += 1)\n\tfor (int b = 0; b < 3; b += 1)\n\t\tif (a < b)\n\t\t\tpairs += 1\n\t\t\ts += alloc \"\" + a + b + \" \"";
            object[] o = Outputs(src);
            Assert.That(o[0], Is.EqualTo(3));
            Assert.That(o[1], Is.EqualTo("01 02 12 "));
        }

        [Test]
        public void ZeroIterationsAndOneIteration()
        {
            Assert.That(Outputs("out int o = 0\nfor (int i = 0; i < 0; i += 1)\n\to += 1")[0], Is.EqualTo(0));
            Assert.That(Outputs("out int o = 0\nfor (int i = 0; i < 1; i += 1)\n\to += 1")[0], Is.EqualTo(1));
        }

        // ---- Scopes and defaults ------------------------------------------------------------

        [Test]
        public void IncrementAndDecrement()
        {
            object[] o = Outputs("out int n = 0\nout float f = 1.5\nfor (int i = 0; i < 5; i++)\n\tn++\nn--\nf++\nf--\nf--");
            Assert.That(o[0], Is.EqualTo(4));
            Assert.That(o[1], Is.EqualTo(0.5f));
        }

        [Test]
        public void BlockVariablesKeepTheirValueUnlessGivenOne()
        {
            // Nothing resets a variable but its own "= value": x keeps counting (1+2+3+4+5), y = 0 starts over.
            const string src = "out int total = 0\nout int other = 0\nfor (int i = 0; i < 5; i += 1)\n\tint x\n\tint y = 0\n\tx += 1\n\ty += 1\n\ttotal += x\n\tother += y";
            object[] o = Outputs(src);
            Assert.That(o[0], Is.EqualTo(15));
            Assert.That(o[1], Is.EqualTo(5));
        }

        [Test]
        public void EveryTypeHasADefault()
        {
            const string src = "out string o = \"x\"\nint i\nfloat f\nbool b\nstring s\nVector2 v\nVector3 w\ntask t\no = alloc \"\" + i + \"|\" + f + \"|\" + b + \"|\" + s + \"|\" + v + \"|\" + w + \"|\" + t";
            Assert.That(Outputs(src)[0], Is.EqualTo("0|0|false||(0, 0)|(0, 0, 0)|finished"));
        }

        [Test]
        public void HeaderRowWithoutDefaultStartsAtDefault()
        {
            object[] o = Outputs("in int a\nin string s\nout float f\nout Vector2 v\nout string echo = \"\"\nf = a\nv = (a, a)\necho = alloc s + a");
            Assert.That(o, Is.EqualTo(new object[] { 0f, default(TinyVector2), "0" }));
        }

        [Test]
        public void RowsAmongTheCodeTakeTheInputsInTheirOrder()
        {
            object[] o = Outputs("out int diff = 0\nin int a = 0\nin int b = 0\ndiff = a - b\nout int sum = 0\nsum = a + b", 10, 3);
            Assert.That(o, Is.EqualTo(new object[] { 7, 13 }));
        }

        [Test]
        public void AnInputIsGivenWhenItsLineRuns()
        {
            // The value given to Start lands on the row's line; before it, the row has no shown value.
            CompiledScript script = CompileOk("in int a = 5\nout int o = 1\no = a", Lang());
            Execution run = new(script);
            run.Start(new object[] { 10 });
            Assert.That(run.CurrentStatement.span.Line, Is.EqualTo(1));
            Assert.That(run.TryGetShownValue(script.inputs[0], out _), Is.False);
            run.Step(); // in int a
            Assert.That(run.GetValue(script.inputs[0]), Is.EqualTo(10));
            Assert.That(run.GetOutputs()[0], Is.EqualTo(0));
            run.Step(); // out int o = 1
            Assert.That(run.GetOutputs()[0], Is.EqualTo(1));
            run.RunToEnd();
            Assert.That(run.GetOutputs()[0], Is.EqualTo(10));
        }

        [TestCase(40f, 8f, false, 52f)]
        [TestCase(40f, 8f, true, 142f)]
        [TestCase(1f, 8f, false, 0f)]
        public void AnOutRowMayComputeItsValue(float attack, float armor, bool isCrit, float expected)
        {
            const string code = "in float attack = 0\n" +
                                "in float armor = 0\n" +
                                "in bool isCrit = false\n" +
                                "float m = isCrit ? 2.5 : 1\n" +
                                "out float result = Max(0, attack * 1.5 * m - armor)";
            Assert.That(Outputs(code, attack, armor, isCrit), Is.EqualTo(new object[] { expected }));
        }

        [Test]
        public void AComputedOutRowRunsWhereItStands()
        {
            // The row's line sets the output; later lines may change it.
            object[] o = Outputs("in int a = 0\nout int r = a * 2\nr += 1", 5);
            Assert.That(o, Is.EqualTo(new object[] { 11 }));
        }

        [Test]
        public void VariablesLeaveScopeWithTheirBlock()
        {
            CompiledScript script = CompileOk("out int o = 0\nif (true)\n\tint inner = 5\n\to = inner\nint after = 1\no += after", Lang());
            Execution run = new(script);
            run.Start();
            VariableSymbol inner = null;
            List<string> seen = new();
            while (run.Status == ExecutionStatus.Running)
            {
                seen.Add(string.Join(",", run.Values.Select(kv => kv.Key.name).OrderBy(n => n)));
                if (inner == null) inner = run.Values.Select(kv => kv.Key).FirstOrDefault(v => v.name == "inner");
                run.Step();
            }
            Assert.That(inner, Is.Not.Null);
            Assert.That(run.TryGetValue(inner, out _), Is.False);
            // Top-level variables exist (at their default) from the start; inner only inside the if.
            Assert.That(seen.First(), Is.EqualTo("after,o"));
            Assert.That(seen.Any(s => s.Contains("inner")), Is.True);
            Assert.That(run.GetOutputs()[0], Is.EqualTo(6));
        }

        // ---- Inputs and outputs -------------------------------------------------------------

        [Test]
        public void InputsAreBoundByPosition()
        {
            const string src = "in string name = \"x\"\nin int count = 0\nout bool success = false\nout int result = 0\nresult = count * 2\nsuccess = name == \"aaa\"";
            object[] o = Outputs(src, "aaa", 10);
            Assert.That(o, Is.EqualTo(new object[] { true, 20 }));
        }

        [Test]
        public void MissingInputsUseTheRowDefaults()
        {
            const string src = "in Vector2 dir = (1, -0.5)\nin int n = -3\nin string s = \"hi\"\nout string o = \"\"\no = alloc \"\" + dir + n + s";
            Assert.That(Outputs(src)[0], Is.EqualTo("(1, -0.5)-3hi"));
            Assert.That(Outputs(src, new TinyVector2(2, 2))[0], Is.EqualTo("(2, 2)-3hi"));
        }

        [Test]
        public void OutputsStartAtTheirDefault()
        {
            Assert.That(Outputs("out float damage = 42.5\nout int unchanged = 7")[0], Is.EqualTo(42.5f));
            Assert.That(Outputs("out float damage = 42.5\nout int unchanged = 7\ndamage += 1")[0], Is.EqualTo(43.5f));
        }

        [Test]
        public void IntInputForAFloatRowIsWidened()
        {
            Assert.That(Outputs("in float f = 0\nout float o = 0\no = f / 2", 3)[0], Is.EqualTo(1.5f));
        }

        [Test]
        public void WrongInputTypeIsARuntimeError()
        {
            MethodResult r = Run("in Vector2 dir = (1, 0)\nout float o = 0", Lang(), "not a vector");
            Assert.That(r.status, Is.EqualTo(ExecutionStatus.Failed));
            Assert.That(r.error.message, Does.Contain("Input 1 ('dir') must be Vector2, but got String"));

            r = Run("in IStats s\nout float o = 0", new CombatRuntime().lang, "not stats");
            Assert.That(r.error.message, Does.Contain("must be IStats"));

            r = Run("in int a = 1\nout float o = 0", Lang(), 1, 2);
            Assert.That(r.error.message, Does.Contain("takes 1 input(s), but 2 were given"));
        }

        [Test]
        public void RefObjectsComeFromTheExecution()
        {
            CombatRuntime rt = new();
            CompiledScript script = CompileOk("out float o = 0\nlink IStats boss\no = Attack(boss)", rt.lang);
            Execution run = new(script);
            run.refs["boss"] = new FakeStats { attack = 99 };
            Assert.That(MethodRunner.Run(run).outputs[0], Is.EqualTo(99f));

            run.refs["boss"] = "wrong type";
            Assert.That(MethodRunner.Run(run).error.message, Does.Contain("link object of 'boss' is not IStats"));
        }

        // ---- Calls and globals --------------------------------------------------------------

        [Test]
        public void RegisteredCallsRunWithConvertedArguments()
        {
            CombatRuntime rt = new();
            RunOk("log alloc \"a\" + \" \" + 1\nlog alloc \"b\" + \" \" + 2.5\nfor (int i = 0; i < 2; i += 1)\n\tlog alloc \"i\" + \" \" + i", rt.lang);
            Assert.That(rt.log, Is.EqualTo(new[] { "a 1", "b 2.5", "i 0", "i 1" }));
        }

        [Test]
        public void GlobalsAreReadEachTime()
        {
            CombatRuntime rt = new();
            int reads = 0;
            rt.lang.FindGlobal("time").Implement(() => { reads++; return (float)reads; });
            Assert.That(RunOk("out float o = 0\no = time + time * 10", rt.lang).outputs[0], Is.EqualTo(21f));
        }

        [Test]
        public void GlobalWithoutValueIsARuntimeError()
        {
            LanguageSchema lang = TestUtil.TestTinyLang_Combat(); // no implementations at all
            Assert.That(Run("out float o = 0\no = time", lang).error.message, Does.Contain("global 'time' has no value"));
        }

        [Test]
        public void VariadicIntrinsics()
        {
            RunOk("task a\ntask b\nstop a, b\nstop a", Lang());
        }

        // ---- Step budget --------------------------------------------------------------------

        [Test]
        public void EndlessLoopStopsWithARuntimeError()
        {
            MethodResult r = Run("out int o = 0\nwhile (true)\n\to += 1", Lang());
            Assert.That(r.status, Is.EqualTo(ExecutionStatus.Failed));
            Assert.That(r.error.message, Does.Contain("Stopped after 100000 statements"));
            Assert.That(r.steps, Is.EqualTo(100000));
            Assert.That((int)r.outputs[0], Is.GreaterThan(1000));
            Assert.That(new[] { 2, 3 }, Does.Contain(r.error.Line));
        }

        [Test]
        public void TightEndlessLoopsAreCaughtToo()
        {
            Assert.That(Run("int k = 0\nwhile (true)\n\tk++", Lang()).error.message, Does.Contain("Stopped after"));
            Assert.That(Run("int k = 0\nfor (;;)\n\tk++", Lang()).error.message, Does.Contain("Stopped after"));
        }

        [Test]
        public void BudgetIsConfigurable()
        {
            CompiledScript script = CompileOk("out int o = 0\nfor (int i = 0; i < 100; i += 1)\n\to += 1", Lang());
            Assert.That(MethodRunner.Run(script, null, new()
	            { maxSteps = 50 }).status, Is.EqualTo(ExecutionStatus.Failed));
            MethodResult ok = MethodRunner.Run(script, null, new()
	            { maxSteps = 1000 });
            Assert.That(ok.status, Is.EqualTo(ExecutionStatus.Finished));
            // the out row + 1 init + 101 conditions + 100 bodies + 100 steps
            Assert.That(ok.steps, Is.EqualTo(303));
        }

        // ---- Stepping and state -------------------------------------------------------------

        [Test]
        public void StepRunsOneStatementAtATime()
        {
            const string src = "out int o = 0\no = 1\nif (o == 1)\n\to = 2\nwhile (o < 4)\n\to += 1\nfor (int i = 0; i < 1; i += 1)\n\to += 10";
            CompiledScript script = CompileOk(src, Lang());
            Execution run = new(script);
            run.Start();
            List<int> lines = new();
            List<object> values = new();
            while (run.Status == ExecutionStatus.Running)
            {
                lines.Add(run.CurrentStatement.span.Line);
                values.Add(run.GetOutputs()[0]);
                run.Step();
            }
            // 1 out row | 2 o = 1 | 3 if | 4 o = 2 | 5 while | 6 o += 1 | 5 | 6 | 5 (false) | 7 for init, 7 cond | 8 | 7 step | 7 cond
            Assert.That(lines, Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 5, 6, 5, 7, 7, 8, 7, 7 }));
            Assert.That(values.Take(6), Is.EqualTo(new object[] { 0, 0, 1, 1, 2, 2 }));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
            Assert.That(run.GetOutputs()[0], Is.EqualTo(14));
            Assert.That(run.CurrentStatement, Is.Null);
        }

        [Test]
        public void PointerHasOneFramePerLevel()
        {
            CompiledScript script = CompileOk("for (int i = 0; i < 2; i += 1)\n\tif (true)\n\t\tlog alloc \"x\" + \" \" + i", Lang());
            Execution run = new(script);
            run.Start();
            while (!(run.CurrentStatement is LogStatement)) run.Step();
            Assert.That(run.main.Frames.Select(f => f.GetType().Name), Is.EqualTo(new[] { "BlockFrame", "ForFrame", "BlockFrame", "BlockFrame" }));
        }

        [Test]
        public void ValuesCanBeEditedBetweenSteps()
        {
            CompiledScript script = CompileOk("out int o = 0\nint x = 1\no = x * 100", Lang());
            Execution run = new(script);
            run.Start();
            run.Step(); // the out row
            run.Step(); // int x = 1
            VariableSymbol x = run.Values.Select(kv => kv.Key).Single(v => v.name == "x");
            run.SetValue(x, 7);
            run.RunToEnd();
            Assert.That(run.GetOutputs()[0], Is.EqualTo(700));
        }

        [Test]
        public void OneCompiledScriptManyIndependentRuns()
        {
            CompiledScript script = CompileOk("in int n = 0\nout int o = 0\no = n * n", Lang());
            Execution a = new(script);
            Execution b = new(script);
            a.Start(new object[] { 3 });
            b.Start(new object[] { 4 });
            a.RunToEnd();
            Assert.That(b.Status, Is.EqualTo(ExecutionStatus.Running));
            b.RunToEnd();
            Assert.That(a.GetOutputs()[0], Is.EqualTo(9));
            Assert.That(b.GetOutputs()[0], Is.EqualTo(16));
        }

        [Test]
        public void StartRestartsFromScratch()
        {
            CompiledScript script = CompileOk("out int o = 0\no += 5", Lang());
            Execution run = new(script);
            Assert.That(MethodRunner.Run(run).outputs[0], Is.EqualTo(5));
            Assert.That(MethodRunner.Run(run).outputs[0], Is.EqualTo(5));
            run.Reset();
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.NotStarted));
            Assert.That(run.Step(), Is.False);
        }

        [Test]
        public void EmptyScriptFinishesAtOnce()
        {
            Execution run = new(CompileOk("// nothing to run", Lang()));
            run.Start();
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
            Assert.That(run.GetOutputs(), Is.Empty);
        }

        [Test]
        public void ScriptsWithErrorsDoNotCompileToARunnableScript()
        {
            Assert.That(CompiledScript.Compile("int x = \"a\"", Lang()), Is.Null);
        }

        [Test]
        public void RunToEndRefusesToWait()
        {
            LanguageSchema lang = TestUtil.LevelLang();
            CompiledScript script = CompileOk("out int o = 0\no = 1\nwait seconds 1\no = 2", lang, ScriptKind.Coroutine);
            MethodResult r = MethodRunner.Run(script);
            Assert.That(r.status, Is.EqualTo(ExecutionStatus.Failed));
            Assert.That(r.error.message, Does.Contain("only a TinyCoroutine can run it"));
            Assert.That(r.outputs[0], Is.EqualTo(1));
        }
    }
}
