using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Tiny.Compiler;
using Tiny.Runtime;
using UnityEngine;
using UnityEngine.TestTools;
using None = System.ValueTuple;

namespace Tiny.Unity.Tests
{
    public class UnityLayerTests
    {
        // Fields whose tuple names the tests read back.
#pragma warning disable 0649
        class Holder
        {
            public TinyUnityMethod<TinyLangTestCombat, (Vector2 hitDir, bool isCrit), float> named;
            public TinyUnityMethod<TinyLangTestCombat, (string name, int count), (bool success, int result)> both;
            public TinyUnityMethod<TinyLangTestCombat, int, bool> single;
            public TinyUnityMethod<TinyLangTestCombat, None, (string label, int total)> noInput;
            public DamageFormula subclass;
        }
#pragma warning restore 0649

        [Serializable]
        class DamageFormula : TinyUnityMethod<TinyLangTestCombat, (Vector2 dir, bool crit), float> { }

        class BrokenLang : TinyLang
        {
            protected override void Define(TinyLangBuilder b) => b.AddFunction("Bad", (IStats s) => s.Attack);
        }

        static FieldInfo Field(string name) => typeof(Holder).GetField(name);

        static T Make<T>(string field, string code) where T : TinyUnityScript, new()
        {
            T f = new()
                { Code = code };
            f.SyncRows(Field(field));
            return f;
        }

        static TestStats Stats(float attack, float armor)
        {
            TestStats s = ScriptableObject.CreateInstance<TestStats>();
            s.attack = attack;
            s.armor = armor;
            return s;
        }

        // ---- Tuple shapes -------------------------------------------------------------------

        [Test]
        public void TupleShapes()
        {
            TupleShape two = TupleShape.Of(typeof((int a, string b)));
            Assert.That(two.isTuple, Is.True);
            Assert.That(two.elementTypes, Is.EqualTo(new[] { typeof(int), typeof(string) }));
            Assert.That(two.Unpack((3, "x")), Is.EqualTo(new object[] { 3, "x" }));
            Assert.That(two.Pack(new object[] { 4, "y" }), Is.EqualTo((4, "y")));

            TupleShape none = TupleShape.Of(typeof(None));
            Assert.That(none.Count, Is.EqualTo(0));
            Assert.That(none.Pack(Array.Empty<object>()), Is.EqualTo(default(None)));

            TupleShape single = TupleShape.Of(typeof(float));
            Assert.That(single.isTuple, Is.False);
            Assert.That(single.Unpack(2.5f), Is.EqualTo(new object[] { 2.5f }));
            Assert.That(single.Pack(new object[] { 2.5f }), Is.EqualTo(2.5f));

            Assert.That(TupleShape.Of(typeof((int, int, int, int, int, int, int, int))).error, Does.Contain("More than 7"));
        }

        [Test]
        public void GeneratedRowsAreNamedAfterTheField()
        {
            TinyUnityMethod<TinyLangTestCombat, (string name, int count), (bool success, int result)> both = Make<TinyUnityMethod<TinyLangTestCombat, (string name, int count), (bool success, int result)>>("both", "");
            Assert.That(both.Code, Is.EqualTo("[In] string name = \"\"\n[In] int count = 0\n[Out] bool success = false\n[Out] int result = 0\n"));

            TinyUnityMethod<TinyLangTestCombat, int, bool> single = Make<TinyUnityMethod<TinyLangTestCombat, int, bool>>("single", "result = true");
            Assert.That(single.Code, Is.EqualTo("[In] int input = 0\n[Out] bool result = false\nresult = true"));

            TinyUnityMethod<TinyLangTestCombat, None, (string label, int total)> noInput = Make<TinyUnityMethod<TinyLangTestCombat, None, (string label, int total)>>("noInput", "");
            Assert.That(noInput.Code, Is.EqualTo("[Out] string label = \"\"\n[Out] int total = 0\n"));

            // A subclass loses the tuple names: its rows get the defaults.
            DamageFormula sub = Make<DamageFormula>("subclass", "");
            Assert.That(sub.Code, Is.EqualTo("[In] Vector2 in1 = (0, 0)\n[In] bool in2 = false\n[Out] float result = 0\n"));
        }

        [Test]
        public void CodeWithRowsIsNeverChanged()
        {
            const string code = "[In] Vector2 dir = (1, 2)\n[Out] float result = 0\nresult = dir.x\n[In] int wrong";
            TinyUnityMethod<TinyLangTestCombat, (Vector2 hitDir, bool isCrit), float> f = new()
                { Code = code };
            Assert.That(f.RowsNeedSync(Field("named")), Is.False);
            Assert.That(f.SyncRows(Field("named")), Is.False);
            Assert.That(f.Script.GetCompiled(), Is.Null); // the rows don't match the signature: an error, not a rewrite
            Assert.That(f.Script.LastCompileResult.Errors.Single().Message, Does.Contain("must be 'bool'"));
            Assert.That(f.Code, Is.EqualTo(code));
        }

        [Test]
        public void CompilingCodeWithoutRowsAddsThem()
        {
            TinyUnityMethod<TinyLangTestCombat, (Vector2 hitDir, bool isCrit), float> f = new()
                { Code = "result = 1" };
            Assert.That(f.Script.GetCompiled(), Is.Not.Null); // without the field, the rows get the default names
            Assert.That(f.Code, Is.EqualTo("[In] Vector2 in1 = (0, 0)\n[In] bool in2 = false\n[Out] float result = 0\nresult = 1"));
        }

        [Test]
        public void RowsSavedApartFromTheCodeMoveIntoIt()
        {
            TinyUnityMethod<TinyLangTestCombat, (Vector2 dir, IStats target), float> f = new()
                { Code = "result = dir.x + Attack(target)" };
            f.inputs.Add(new()
	            { name = "dir", typeName = "Vector2", value = "(2, 0)" });
            f.inputs.Add(new()
	            { name = "target", typeName = "IStats", value = "@Ref" });
            f.outputs.Add(new()
	            { name = "result", typeName = "float", value = "0" });
            f.MoveSavedRowsIntoCode();
            Assert.That(f.Code, Is.EqualTo("[In] Vector2 dir = (2, 0)\n[In] IStats target\n[Out] float result = 0\nresult = dir.x + Attack(target)"));
            Assert.That(f.inputs, Is.Empty);
            Assert.That(f.outputs, Is.Empty);
            Assert.That(f.Script.GetCompiled(), Is.Not.Null);
        }

        // ---- Language -----------------------------------------------------------------------

        [Test]
        public void LanguageRegistration()
        {
            TinyLangTestCombat lang = TinyLang.Get<TinyLangTestCombat>();
            Assert.That(TinyLang.Get<TinyLangTestCombat>(), Is.SameAs(lang));
            LanguageSchema s = lang.Schema;
            Assert.That(s.FindType("IStats").Kind, Is.EqualTo(TypeKind.Reference));
            Assert.That(s.FindFunctions("Attack").Single().ToString(), Is.EqualTo("Attack(IStats) → float"));
            Assert.That(s.FindFunctions("Log").Count, Is.EqualTo(2));
            Assert.That(s.FindGlobal("time").Type, Is.EqualTo(TinyType.Float));
            Assert.That(lang.FindType(typeof(Vector2)).Name, Is.EqualTo("Vector2"));
            Assert.That(lang.FindType(typeof(IStats)).Name, Is.EqualTo("IStats"));
            Assert.That(lang.FindType(typeof(double)), Is.Null);
        }

        [Test]
        public void UniLangAddsVectorsToTinyLang()
        {
            Assert.That(TinyLang.Get<TinyLang>().Schema.FindType("Vector2"), Is.Null);
            Assert.That(TinyLang.Get<TinyLang>().FindType(typeof(Vector3)), Is.Null);
            Assert.That(TinyLang.Get<UniLang>().Schema.FindType("Vector3").FindProperty("z"), Is.Not.Null);
            Dictionary<string, object> vars = new()
	            { ["v"] = new Vector3(1, 2, 3) };
            TinyLang.Run<UniLang>("[In] Vector3 v = (0, 0, 0)\n[Out] float o = 0\no = (-(v * 2) + (0, 0, 10)).z + Clamp(v.x, 0, 0.5)", vars);
            Assert.That(vars["o"], Is.EqualTo(4.5f));
        }

        [Test]
        public void VectorCastsAndIntVectors()
        {
            Dictionary<string, object> vars = new()
	            { ["v"] = new Vector3(1.5f, -2.5f, 3) };
            TinyLang.Run<UniLang>("[In] Vector3 v = (0, 0, 0)\n[Out] Vector2 flat = (0, 0)\n[Out] Vector2Int cell = (0, 0)\n[Out] Vector3Int r = (0, 0, 0)\n[Out] Vector3 sum = (0, 0, 0)\n" +
                "flat = (Vector2) v\ncell = (Vector2Int) flat + (1, 1) * 2\nr = Round(v) + (Vector3Int) cell\nsum = v + r", vars);
            Assert.That(vars["flat"], Is.EqualTo(new Vector2(1.5f, -2.5f)));
            Assert.That(vars["cell"], Is.EqualTo(new Vector2Int(3, 0)));
            Assert.That(vars["r"], Is.EqualTo(new Vector3Int(5, -3, 3)));
            Assert.That(vars["sum"], Is.EqualTo(new Vector3(6.5f, -5.5f, 6)));
        }

        [Test]
        public void UsingATypeBeforeRegisteringItIsReported()
        {
            InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => { LanguageSchema unused = TinyLang.Get<BrokenLang>().Schema; });
            Assert.That(e.Message, Does.Contain("IStats is not registered"));
        }

        // ---- Running ------------------------------------------------------------------------

        [Test]
        public void UniMethodRunsEndToEnd()
        {
            TinyUnityMethod<TinyLangTestCombat, (Vector2 hitDir, bool isCrit), float> f = Make<TinyUnityMethod<TinyLangTestCombat, (Vector2 hitDir, bool isCrit), float>>("named",
                "[Ref] IStats stats\nfloat m = isCrit ? 2.5 : 1\nfloat damage = Max(0, Attack(stats) * m - Armor(stats))\nresult = damage + hitDir.x");
            TestStats goblin = Stats(40, 8);
            f.refs.Add(new()
                { name = "stats", value = goblin, typeName = "IStats" });
            try
            {
                Assert.That(f.Run((Vector2.right, false)), Is.EqualTo(33f));
                Assert.That(f.Run((new(3, 0), true)), Is.EqualTo(95f));
                Assert.That(f.Script.Execution.Status, Is.EqualTo(ExecutionStatus.Finished));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(goblin);
            }
        }

        [Test]
        public void RefListsComeFromTheInspectorObjects()
        {
            TinyUnityMethod<TinyLangTestCombat, None, float> f = new()
                { Code = "[Out] float result = 0\n[Ref] list<IStats> all\nfor (IStats s in all)\n\tresult += Attack(s)" };
            TestStats a = Stats(10, 0), b = Stats(5, 0);
            f.refs.Add(new()
                { name = "all", typeName = "list<IStats>", items = new() { a, b } });
            try
            {
                Assert.That(f.Run(default), Is.EqualTo(15f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(a);
                UnityEngine.Object.DestroyImmediate(b);
            }
        }

        [Test]
        public void MethodRunDebugPausesAtTheFieldsBreakpoints()
        {
            TinyUnityMethod<TinyLangTestCombat, int, int> f = new()
                { Code = "[In] int input = 0\n[Out] int result = 0\nresult = input\nresult += 1" };
            f.breakpoints.Add(4);
            Assert.That(f.Run(1), Is.EqualTo(2));
            TinyMethod<TinyLangTestCombat, int, int> method = f.RunDebug(10);
            try
            {
                Assert.That(method.IsPaused, Is.True);
                Assert.That(TinyRunner.IsRegistered(method.Execution), Is.True);
                method.Continue();
                Assert.That(method.Result, Is.EqualTo(11));
            }
            finally
            {
                method.Stop();
                TinyRunner.TickAll(0);
            }
        }

        [Test]
        public void RunTakesUnityValuesByName()
        {
            const string code = "[In] Vector2 dir = (0, 0)\n[Out] Vector2 push = (0, 0)\n[Out] float damage = 0\n" +
                                "[Ref] IStats stats\npush = dir * 2\ndamage = Attack(stats) - Armor(stats)";
            TestStats goblin = Stats(40, 8);
            GameObject go = new("not stats");
            try
            {
                Dictionary<string, object> vars = new()
	                { ["dir"] = Vector2.right, ["stats"] = goblin };
                TinyLang.Run<TinyLangTestCombat>(code, vars);
                Assert.That(vars["push"], Is.EqualTo(new Vector2(2, 0)));
                Assert.That(vars["damage"], Is.EqualTo(32f));
                Assert.That(vars["dir"], Is.EqualTo(Vector2.right));
                Assert.That(vars["stats"], Is.SameAs(goblin));

                Dictionary<string, object> wrong = new()
	                { ["dir"] = Vector2.right, ["stats"] = go.transform };
                ArgumentException e = Assert.Throws<ArgumentException>(() => TinyLang.Run<TinyLangTestCombat>(code, wrong));
                Assert.That(e.Message, Is.EqualTo("'stats' expects IStats, got Transform"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(goblin);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void VectorsCrossTheBoundary()
        {
            TinyUnityMethod<TinyLangTestCombat, Vector2, Vector2> f = new()
                { Code = "result = -(input * 2) + (1, 1)" };
            f.SyncRows(null);
            Assert.That(f.Run(new(1, 2)), Is.EqualTo(new Vector2(-1, -3)));
        }

        [Test]
        public void CompileErrorsLogAndReturnDefault()
        {
            TinyUnityMethod<TinyLangTestCombat, int, bool> f = Make<TinyUnityMethod<TinyLangTestCombat, int, bool>>("single", "result = nope");
            LogAssert.Expect(LogType.Error, new Regex("Line 3: Unknown name 'nope'"));
            Assert.That(f.Run(4), Is.False);
        }

        [Test]
        public void RuntimeErrorsLogAndReturnDefault()
        {
            TinyUnityMethod<TinyLangTestCombat, int, bool> f = Make<TinyUnityMethod<TinyLangTestCombat, int, bool>>("single", "int z = 0\nint x = input / z\nresult = true");
            LogAssert.Expect(LogType.Error, new Regex("Line 4: Division by zero"));
            Assert.That(f.Run(4), Is.False);
            Assert.That(f.Script.Execution.Status, Is.EqualTo(ExecutionStatus.Failed));
        }

        [Test]
        public void EditorRunUsesTheRowDefaults()
        {
            TinyUnityMethod<TinyLangTestCombat, (Vector2 hitDir, bool isCrit), float> f = new()
                { Code = "[Out] float result = 0\n[In] Vector2 hitDir = (5, 0)\n[In] bool isCrit = true\nresult = hitDir.x + (isCrit ? 100 : 0)" };
            CompiledScript script = f.Script.GetCompiled();
            Execution run = f.Script.GetExecution(script);
            run.Start();
            run.RunToEnd();
            Assert.That(run.GetOutputs()[0], Is.EqualTo(105f));
        }

        [Test]
        public void RowErrorsPointAtTheRowsLine()
        {
            TinyUnityMethod<TinyLangTestCombat, int, bool> f = new()
                { Code = "[Out] bool result = false\n[In] int input = 1.5\nresult = true" };
            Assert.That(f.Script.GetCompiled(), Is.Null);
            Diagnostic d = f.Script.LastCompileResult.Errors.Single();
            Assert.That(d.Line, Is.EqualTo(2));
            Assert.That(f.Script.CompileProblem(), Does.Contain("Line 2: "));
        }

        [Test]
        public void UnregisteredSignatureTypeIsReported()
        {
            TinyUnityMethod<TinyLangTestCombat, double, bool> f = new()
                { Code = "" };
            Assert.That(f.Script.GetCompiled(), Is.Null);
            Assert.That(f.Script.SignatureError, Does.Contain("Double is not registered"));
        }

        [Test]
        public void CoroutineWithoutWaitsFinishesInRun()
        {
            TinyUnityCoroutine<TinyLangTestCombat, int, int> f = new()
                { Code = "result = input * 2" };
            f.SyncRows(null);
            TinyCoroutine<TinyLangTestCombat, int, int> run = f.Run(21);
            Assert.That(run.IsDone, Is.True);
            Assert.That(run.Result, Is.EqualTo(42));
            Assert.That(TinyRunner.IsRegistered(f.Script.Execution), Is.False);
        }

        [Test]
        public void CoroutineWaitsAndIsTickedByTheRunner()
        {
            TinyUnityCoroutine<TinyLangTestCombat, int, int> f = new()
                { Code = "result = 1\nwait Seconds(1)\nresult = input" };
            f.SyncRows(null);
            TinyCoroutine<TinyLangTestCombat, int, int> run = f.Run(7);
            try
            {
                Assert.That(run.IsRunning, Is.True);
                Assert.That(((IEnumerator)run).MoveNext(), Is.True);
                Assert.Throws<InvalidOperationException>(() => { int unused = run.Result; });
                TinyRunner.TickAll(0.6f);
                run.Pause();
                Assert.That(run.IsPaused, Is.True);
                Assert.That(f.Coroutine.IsPaused, Is.True);
                TinyRunner.TickAll(5f); // paused: time is frozen
                Assert.That(run.IsDone, Is.False);
                run.Continue();
                TinyRunner.TickAll(0.6f);
                Assert.That(run.IsDone, Is.True);
                Assert.That(run.Result, Is.EqualTo(7));
            }
            finally
            {
                f.Coroutine.Stop();
                TinyRunner.TickAll(0);
            }
        }

        [Test]
        public void RunAgainRestartsTheSameRun()
        {
            TinyUnityCoroutine<TinyLangTestCombat, int, int> f = new()
                { Code = "wait Seconds(1)\nresult = input" };
            f.SyncRows(null);
            TinyCoroutine<TinyLangTestCombat, int, int> first = f.Run(1);
            TinyCoroutine<TinyLangTestCombat, int, int> second = f.Run(2);
            try
            {
                Assert.That(second, Is.SameAs(first));
                Assert.That(second.IsRunning, Is.True);
                TinyRunner.TickAll(2f);
                Assert.That(second.Result, Is.EqualTo(2));
            }
            finally
            {
                f.Coroutine.Stop();
                TinyRunner.TickAll(0);
            }
        }

        [Test]
        public void ForkedTasksRunOnTheRunner()
        {
            TinyUnityCoroutine<TinyLangTestCombat, None, int> f = new()
                { Code = "task a = fork\n\twait Seconds(1)\ntask b = fork\n\twait Seconds(0.5)\n\tresult += 1\nwait all a, b\nresult += 10" };
            f.SyncRows(null);
            TinyCoroutine<TinyLangTestCombat, None, int> run = f.Run(default);
            try
            {
                TinyRunner.TickAll(0.6f);
                Assert.That(f.Script.Execution.Tasks[1].IsRunning, Is.False);
                Assert.That(run.IsDone, Is.False);
                TinyRunner.TickAll(0.6f);
                Assert.That(run.IsDone, Is.True);
                Assert.That(run.Result, Is.EqualTo(11));
            }
            finally
            {
                f.Coroutine.Stop();
                TinyRunner.TickAll(0);
            }
        }

        [Test]
        public void EditingThePausedCodeKeepsTheRunGoing()
        {
            TinyUnityCoroutine<TinyLangTestCombat, int, int> f = new()
                { Code = "int a = input\nwait Seconds(1)\nresult = a" };
            f.SyncRows(null);
            TinyCoroutine<TinyLangTestCombat, int, int> run = f.Run(5);
            try
            {
                run.Pause();
                Execution before = f.Script.Execution;
                f.Code = "int a = input\nwait Seconds(1)\nresult = a * 100";
                Execution after = f.Script.GetExecution(f.Script.GetCompiled());
                Assert.That(after, Is.SameAs(before));
                Assert.That(after.CurrentWait, Is.Not.Null);
                run.Continue();
                TinyRunner.TickAll(1.1f);
                Assert.That(run.Result, Is.EqualTo(500));
            }
            finally
            {
                f.Coroutine.Stop();
                TinyRunner.TickAll(0);
            }
        }

        [Test]
        public void DestroyedOwnerStopsTheRun()
        {
            GameObject go = new("owner");
            TinyUnityCoroutine<TinyLangTestCombat, int, int> f = new()
                { Code = "wait Seconds(1)\nresult = 1" };
            f.SyncRows(null);
            TinyCoroutine<TinyLangTestCombat, int, int> run = f.Run(0, go);
            UnityEngine.Object.DestroyImmediate(go);
            TinyRunner.TickAll(0.1f);
            Assert.That(run.IsRunning, Is.False);
            Assert.That(f.Script.Execution.Status, Is.EqualTo(ExecutionStatus.Stopped));
        }

        [Test]
        public void UnityYieldInstructionsInRegisteredCoroutines()
        {
            // TinyLangTestCombat's Shake yields a WaitForSeconds: the runner reads its seconds.
            TinyUnityCoroutine<TinyLangTestCombat, None, int> f = new()
                { Code = "wait Shake(0.5)\nresult = 1" };
            f.SyncRows(null);
            LogAssert.Expect(LogType.Log, "Shaking...");
            TinyCoroutine<TinyLangTestCombat, None, int> run = f.Run(default);
            try
            {
                TinyRunner.TickAll(0.3f);
                Assert.That(run.IsDone, Is.False);
                LogAssert.Expect(LogType.Log, "...done shaking");
                TinyRunner.TickAll(0.3f);
                Assert.That(run.IsDone, Is.True);
            }
            finally
            {
                f.Coroutine.Stop();
                TinyRunner.TickAll(0);
            }
        }

        [Test]
        public void RuntimeErrorInACoroutineIsLoggedWhenItEnds()
        {
            TinyUnityCoroutine<TinyLangTestCombat, int, int> f = new()
                { Code = "wait Frame()\nresult = 1 / input" };
            f.SyncRows(null);
            TinyCoroutine<TinyLangTestCombat, int, int> run = f.Run(0);
            LogAssert.Expect(LogType.Error, new Regex("Line 4: Division by zero"));
            TinyRunner.TickAll(0.1f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Failed));
        }
    }
}
