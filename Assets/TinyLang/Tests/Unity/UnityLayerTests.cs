using System;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Tiny.Compiler;
using Tiny.Runtime;
using Tiny.Samples;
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
            public TinyMethod<CombatLang, (Vector2 hitDir, bool isCrit), float> named;
            public TinyMethod<CombatLang, (string name, int count), (bool success, int result)> both;
            public TinyMethod<CombatLang, int, bool> single;
            public TinyMethod<CombatLang, None, (string label, int total)> noInput;
            [TinyRowNames(In = new[] { "dir", "crit" }, Out = new[] { "damage" })]
            public DamageFormula subclass;
        }
#pragma warning restore 0649

        [Serializable]
        class DamageFormula : TinyMethod<CombatLang, (Vector2 dir, bool crit), float> { }

        class BrokenLang : TinyLang
        {
            protected override void Define(TinyLangBuilder b) => b.AddFunction("Bad", (IStats s) => s.Attack);
        }

        static FieldInfo Field(string name) => typeof(Holder).GetField(name);

        static T Make<T>(string field, string code) where T : TinyScriptField, new()
        {
            var f = new T { Code = code };
            f.SyncRows(Field(field));
            return f;
        }

        static StatsAsset Stats(float attack, float armor)
        {
            var s = ScriptableObject.CreateInstance<StatsAsset>();
            typeof(StatsAsset).GetField("attack", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(s, attack);
            typeof(StatsAsset).GetField("armor", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(s, armor);
            return s;
        }

        // ---- Tuple shapes -------------------------------------------------------------------

        [Test]
        public void TupleShapes()
        {
            TupleShape two = TupleShape.Of(typeof((int a, string b)));
            Assert.That(two.IsTuple, Is.True);
            Assert.That(two.ElementTypes, Is.EqualTo(new[] { typeof(int), typeof(string) }));
            Assert.That(two.Unpack((3, "x")), Is.EqualTo(new object[] { 3, "x" }));
            Assert.That(two.Pack(new object[] { 4, "y" }), Is.EqualTo((4, "y")));

            TupleShape none = TupleShape.Of(typeof(None));
            Assert.That(none.Count, Is.EqualTo(0));
            Assert.That(none.Pack(new object[0]), Is.EqualTo(default(None)));

            TupleShape single = TupleShape.Of(typeof(float));
            Assert.That(single.IsTuple, Is.False);
            Assert.That(single.Unpack(2.5f), Is.EqualTo(new object[] { 2.5f }));
            Assert.That(single.Pack(new object[] { 2.5f }), Is.EqualTo(2.5f));

            Assert.That(TupleShape.Of(typeof((int, int, int, int, int, int, int, int))).Error, Does.Contain("More than 7"));
        }

        [Test]
        public void RowNamesComeFromTheField()
        {
            var both = Make<TinyMethod<CombatLang, (string name, int count), (bool success, int result)>>("both", "");
            Assert.That(both.Inputs.Select(r => r.name), Is.EqualTo(new[] { "name", "count" }));
            Assert.That(both.Outputs.Select(r => r.name), Is.EqualTo(new[] { "success", "result" }));
            Assert.That(both.Inputs.Select(r => r.typeName), Is.EqualTo(new[] { "string", "int" }));

            var single = Make<TinyMethod<CombatLang, int, bool>>("single", "");
            Assert.That(single.Inputs.Single().name, Is.EqualTo("in1"));
            Assert.That(single.Outputs.Single().name, Is.EqualTo("out1"));

            var noInput = Make<TinyMethod<CombatLang, None, (string label, int total)>>("noInput", "");
            Assert.That(noInput.Inputs, Is.Empty);
            Assert.That(noInput.Outputs.Select(r => r.name), Is.EqualTo(new[] { "label", "total" }));

            // A subclass loses the tuple names; [TinyRowNames] brings them back.
            var sub = Make<DamageFormula>("subclass", "");
            Assert.That(sub.Inputs.Select(r => r.name), Is.EqualTo(new[] { "dir", "crit" }));
            Assert.That(sub.Outputs.Single().name, Is.EqualTo("damage"));
        }

        [Test]
        public void RowsKeepNamesAndValuesWhileTheTypeMatches()
        {
            var f = Make<TinyMethod<CombatLang, (Vector2 hitDir, bool isCrit), float>>("named", "");
            f.inputs[0].name = "renamed";
            f.inputs[0].value = "(1, 2)";
            Assert.That(f.SyncRows(Field("named")), Is.False);
            Assert.That(f.Inputs[0].name, Is.EqualTo("renamed"));
            Assert.That(f.Inputs[0].value, Is.EqualTo("(1, 2)"));
            Assert.That(f.Inputs[1].value, Is.EqualTo("false"));

            // The C# type at that position changed: the row resets.
            f.inputs[0].typeName = "int";
            Assert.That(f.SyncRows(Field("named")), Is.True);
            Assert.That(f.Inputs[0].name, Is.EqualTo("hitDir"));
            Assert.That(f.Inputs[0].value, Is.EqualTo("(0, 0)"));
        }

        [Test]
        public void RowsMadeWithoutNamesAdoptThem()
        {
            var f = new TinyMethod<CombatLang, (Vector2 hitDir, bool isCrit), float> { Code = "" };
            f.GetCompiled(); // makes rows without knowing the field
            Assert.That(f.Inputs[0].name, Is.EqualTo("in1"));
            Assert.That(f.RowsNeedSync(Field("named")), Is.True);
            f.SyncRows(Field("named"));
            Assert.That(f.Inputs.Select(r => r.name), Is.EqualTo(new[] { "hitDir", "isCrit" }));
            Assert.That(f.RowsNeedSync(Field("named")), Is.False);
        }

        // ---- Language -----------------------------------------------------------------------

        [Test]
        public void LanguageRegistration()
        {
            var lang = TinyLang.Get<CombatLang>();
            Assert.That(TinyLang.Get<CombatLang>(), Is.SameAs(lang));
            LanguageSchema s = lang.Schema;
            Assert.That(s.FindType("IStats").Kind, Is.EqualTo(TypeKind.Reference));
            Assert.That(s.FindFunctions("Attack").Single().ToString(), Is.EqualTo("Attack(IStats) → float"));
            Assert.That(s.FindFunctions("Log").Count, Is.EqualTo(2));
            Assert.That(s.FindGlobal("time").Type, Is.EqualTo(TinyType.Float));
            Assert.That(lang.FindType(typeof(Vector2)), Is.EqualTo(TinyType.Vector2));
            Assert.That(lang.FindType(typeof(IStats)).Name, Is.EqualTo("IStats"));
            Assert.That(lang.FindType(typeof(double)), Is.Null);
        }

        [Test]
        public void UsingATypeBeforeRegisteringItIsReported()
        {
            var e = Assert.Throws<InvalidOperationException>(() => { var unused = TinyLang.Get<BrokenLang>().Schema; });
            Assert.That(e.Message, Does.Contain("IStats is not registered"));
        }

        // ---- Running ------------------------------------------------------------------------

        [Test]
        public void TinyMethodRunsEndToEnd()
        {
            var f = Make<TinyMethod<CombatLang, (Vector2 hitDir, bool isCrit), float>>("named",
                "IStats stats = @UniRef\nfloat m = Select(isCrit, 2.5, 1)\nfloat damage = Max(0, Attack(stats) * m - Armor(stats))\nout1 = damage + X(hitDir)");
            StatsAsset goblin = Stats(40, 8);
            f.uniRefs.Add(new TinyUniRef { name = "stats", value = goblin, typeName = "IStats" });
            try
            {
                Assert.That(f.Run((Vector2.right, false)), Is.EqualTo(33f));
                Assert.That(f.Run((new Vector2(3, 0), true)), Is.EqualTo(95f));
                Assert.That(f.LastRun.Status, Is.EqualTo(ExecutionStatus.Finished));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(goblin);
            }
        }

        [Test]
        public void TupleOutputsAndNoInputs()
        {
            var f = Make<TinyMethod<CombatLang, None, (string label, int total)>>("noInput",
                "for (int i = 1; i <= 10; i += 1) {\n  total += i\n}\nlabel = \"sum\"");
            var (label, total) = f.Run(default);
            Assert.That(label, Is.EqualTo("sum"));
            Assert.That(total, Is.EqualTo(55));
        }

        [Test]
        public void SingleValues()
        {
            var f = Make<TinyMethod<CombatLang, int, bool>>("single", "out1 = in1 % 2 == 0");
            Assert.That(f.Run(4), Is.True);
            Assert.That(f.Run(7), Is.False);
        }

        [Test]
        public void VectorsCrossTheBoundary()
        {
            var f = new TinyMethod<CombatLang, Vector2, Vector2> { Code = "out1 = -(in1 * 2) + (1, 1)" };
            f.SyncRows(null);
            Assert.That(f.Run(new Vector2(1, 2)), Is.EqualTo(new Vector2(-1, -3)));
        }

        [Test]
        public void CompileErrorsLogAndReturnDefault()
        {
            var f = Make<TinyMethod<CombatLang, int, bool>>("single", "out1 = nope");
            LogAssert.Expect(LogType.Error, new Regex("Line 1: Unknown name 'nope'"));
            Assert.That(f.Run(4), Is.False);
        }

        [Test]
        public void RuntimeErrorsLogAndReturnDefault()
        {
            var f = Make<TinyMethod<CombatLang, int, bool>>("single", "int z = 0\nint x = in1 / z\nout1 = true");
            LogAssert.Expect(LogType.Error, new Regex("Line 2: Division by zero"));
            Assert.That(f.Run(4), Is.False);
            Assert.That(f.LastRun.Status, Is.EqualTo(ExecutionStatus.Failed));
        }

        [Test]
        public void EditorRunUsesTheRowDefaults()
        {
            var f = Make<TinyMethod<CombatLang, (Vector2 hitDir, bool isCrit), float>>("named", "out1 = X(hitDir) + (isCrit ? 100 : 0)");
            f.inputs[0].value = "(5, 0)";
            f.inputs[1].value = "true";
            CompiledScript script = f.GetCompiled();
            Execution run = f.GetExecution(script);
            run.Start(f.EditorInputs(script));
            run.RunToEnd();
            Assert.That(run.GetOutputs()[0], Is.EqualTo(105f));
        }

        [Test]
        public void HeaderRowErrorsPointAtTheRow()
        {
            var f = Make<TinyMethod<CombatLang, int, bool>>("single", "out1 = true");
            f.inputs[0].value = "1.5";
            Assert.That(f.GetCompiled(), Is.Null);
            Diagnostic d = f.LastCompileResult.Errors.Single();
            Assert.That(d.Line, Is.EqualTo(1));
            Assert.That(TinyScriptField.Describe(d.Line, 2), Is.EqualTo("Signature row 1"));
        }

        [Test]
        public void UnregisteredSignatureTypeIsReported()
        {
            var f = new TinyMethod<CombatLang, double, bool> { Code = "" };
            Assert.That(f.GetCompiled(), Is.Null);
            Assert.That(f.SignatureError, Does.Contain("Double is not registered"));
        }

        [Test]
        public void CoroutineWithoutWaitsFinishesInRun()
        {
            var f = new TinyCoroutine<CombatLang, int, int> { Code = "out1 = in1 * 2" };
            f.SyncRows(null);
            TinyRun<int> run = f.Run(21);
            Assert.That(run.IsDone, Is.True);
            Assert.That(run.Result, Is.EqualTo(42));
            Assert.That(TinyRunner.IsRegistered(f.LastRun), Is.False);
        }

        [Test]
        public void CoroutineWaitsAndIsTickedByTheRunner()
        {
            var f = new TinyCoroutine<CombatLang, int, int> { Code = "out1 = 1\nWaitSeconds(1)\nout1 = in1" };
            f.SyncRows(null);
            TinyRun<int> run = f.Run(7);
            try
            {
                Assert.That(run.IsRunning, Is.True);
                Assert.That(run.keepWaiting, Is.True);
                Assert.Throws<InvalidOperationException>(() => { int unused = run.Result; });
                TinyRunner.TickAll(0.6f);
                run.Pause();
                Assert.That(run.IsPaused, Is.True);
                Assert.That(f.IsPaused, Is.True);
                TinyRunner.TickAll(5f); // paused: time is frozen
                Assert.That(run.IsDone, Is.False);
                run.Continue();
                TinyRunner.TickAll(0.6f);
                Assert.That(run.IsDone, Is.True);
                Assert.That(run.Result, Is.EqualTo(7));
            }
            finally
            {
                f.Stop();
                TinyRunner.TickAll(0);
            }
        }

        [Test]
        public void RunAgainRestartsAndOldHandlesKnowIt()
        {
            var f = new TinyCoroutine<CombatLang, int, int> { Code = "WaitSeconds(1)\nout1 = in1" };
            f.SyncRows(null);
            TinyRun<int> first = f.Run(1);
            TinyRun<int> second = f.Run(2);
            try
            {
                Assert.That(first.IsRunning, Is.False);
                Assert.That(first.keepWaiting, Is.False);
                Assert.That(second.IsRunning, Is.True);
                TinyRunner.TickAll(2f);
                Assert.That(second.Result, Is.EqualTo(2));
            }
            finally
            {
                f.Stop();
                TinyRunner.TickAll(0);
            }
        }

        [Test]
        public void ForkedTasksRunOnTheRunner()
        {
            var f = new TinyCoroutine<CombatLang, None, int> { Code = "task a = fork WaitSeconds(1)\ntask b = fork {\n  WaitSeconds(0.5)\n  out1 += 1\n}\nWaitAll(a, b)\nout1 += 10" };
            f.SyncRows(null);
            TinyRun<int> run = f.Run(default);
            try
            {
                TinyRunner.TickAll(0.6f);
                Assert.That(f.LastRun.Tasks[1].IsRunning, Is.False);
                Assert.That(run.IsDone, Is.False);
                TinyRunner.TickAll(0.6f);
                Assert.That(run.IsDone, Is.True);
                Assert.That(run.Result, Is.EqualTo(11));
            }
            finally
            {
                f.Stop();
                TinyRunner.TickAll(0);
            }
        }

        [Test]
        public void EditingThePausedCodeKeepsTheRunGoing()
        {
            var f = new TinyCoroutine<CombatLang, int, int> { Code = "int a = in1\nWaitSeconds(1)\nout1 = a" };
            f.SyncRows(null);
            TinyRun<int> run = f.Run(5);
            try
            {
                run.Pause();
                Execution before = f.LastRun;
                f.Code = "int a = in1\nWaitSeconds(1)\nout1 = a * 100";
                Execution after = f.GetExecution(f.GetCompiled());
                Assert.That(after, Is.SameAs(before));
                Assert.That(after.CurrentWait, Is.Not.Null);
                run.Continue();
                TinyRunner.TickAll(1.1f);
                Assert.That(run.Result, Is.EqualTo(500));
            }
            finally
            {
                f.Stop();
                TinyRunner.TickAll(0);
            }
        }

        [Test]
        public void DestroyedOwnerStopsTheRun()
        {
            var go = new GameObject("owner");
            var f = new TinyCoroutine<CombatLang, int, int> { Code = "WaitSeconds(1)\nout1 = 1" };
            f.SyncRows(null);
            TinyRun<int> run = f.Run(0, go);
            UnityEngine.Object.DestroyImmediate(go);
            TinyRunner.TickAll(0.1f);
            Assert.That(run.IsRunning, Is.False);
            Assert.That(f.LastRun.Status, Is.EqualTo(ExecutionStatus.Stopped));
        }

        [Test]
        public void UnityYieldInstructionsInRegisteredCoroutines()
        {
            // CombatLang's Shake yields a WaitForSeconds: the runner reads its seconds.
            var f = new TinyCoroutine<CombatLang, None, int> { Code = "Shake(0.5)\nout1 = 1" };
            f.SyncRows(null);
            LogAssert.Expect(LogType.Log, "Shaking...");
            TinyRun<int> run = f.Run(default);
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
                f.Stop();
                TinyRunner.TickAll(0);
            }
        }

        [Test]
        public void RuntimeErrorInACoroutineIsLoggedWhenItEnds()
        {
            var f = new TinyCoroutine<CombatLang, int, int> { Code = "WaitFrame()\nout1 = 1 / in1" };
            f.SyncRows(null);
            TinyRun<int> run = f.Run(0);
            LogAssert.Expect(LogType.Error, new Regex("Line 2: Division by zero"));
            TinyRunner.TickAll(0.1f);
            Assert.That(run.Failed, Is.True);
        }

        [Test]
        public void CurveSampleDrawsItsFunction()
        {
            var go = new GameObject("Curve");
            try
            {
                var curve = go.AddComponent<TinyCurve>();
                curve.points = 5;
                curve.shape.Code = "point = (t * 4, t * t, 0)";
                curve.Rebuild();
                var line = go.GetComponent<LineRenderer>();
                Assert.That(line.positionCount, Is.EqualTo(5));
                Assert.That(line.GetPosition(4), Is.EqualTo(new Vector3(4, 1, 0)));
                Assert.That(line.GetPosition(2), Is.EqualTo(new Vector3(2, 0.25f, 0)));
                // Broken code: the last good line stays.
                curve.shape.Code = "point = (";
                curve.Rebuild();
                Assert.That(line.GetPosition(4), Is.EqualTo(new Vector3(4, 1, 0)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void MoverSampleFollowsItsFunction()
        {
            var go = new GameObject("Mover");
            try
            {
                var mover = go.AddComponent<TinyMover>();
                TinyScriptField.SyncRows(mover);
                Assert.That(mover.path.Inputs[0].name, Is.EqualTo("t"));
                Assert.That(mover.path.TryRun(0, out Vector3 p), Is.True);
                Assert.That(p, Is.EqualTo(new Vector3(0, 0.5f, 0)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void SampleComponentCompiles()
        {
            var go = new GameObject("Enemy");
            try
            {
                var combat = go.AddComponent<EnemyCombat>();
                foreach (FieldInfo fi in typeof(EnemyCombat).GetFields())
                {
                    if (!(fi.GetValue(combat) is TinyScriptField field)) continue;
                    field.SyncRows(fi);
                    string problems = field.SignatureError ?? string.Join("\n", field.LastCompileResult?.Diagnostics.Select(d => d.ToString()) ?? new string[0]);
                    Assert.That(field.GetCompiled(), Is.Not.Null, fi.Name + ": " + problems + "\n" + string.Join("\n", field.LastCompileResult?.Diagnostics.Select(d => d.ToString()) ?? new string[0]));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
