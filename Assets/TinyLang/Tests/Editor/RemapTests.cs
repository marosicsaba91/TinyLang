using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Tiny.Runtime;
using static Tiny.Compiler.Tests.RunUtil;

namespace Tiny.Compiler.Tests
{
    /// <summary>Editing the code of a paused run (spec 5.3).</summary>
    public class RemapTests
    {
        sealed class Level
        {
            public readonly LanguageSchema lang = TestUtil.LevelLang();
            public readonly List<string> log = new List<string>();

            public Level()
            {
                lang.FindFunctions("Log")[0].Implement(a => { log.Add((string)a[0]); return null; });
                lang.FindFunctions("Flash")[0].Implement(a => { log.Add("flash " + ValueText.Float((float)a[1])); return null; });
                lang.FindGlobal("time").Implement(() => 0f);
            }

            public CompiledScript Compile(string source) => CompileOk(source, lang, ScriptKind.Coroutine);

            public Execution Start(string source)
            {
                Execution run = new Execution(Compile(source));
                run.Start();
                return run;
            }

            public void Edit(Execution run, string source) => Assert.That(run.Recompile(Compile(source)), Is.True);

            public void Finish(Execution run)
            {
                run.Continue();
                for (int i = 0; i < 10_000 && run.Status == ExecutionStatus.Running; i++) run.Tick(0.1f);
                Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished), run.Error?.ToString());
            }
        }

        static int Line(Execution run) => run.CurrentStatement?.Span.Line ?? -1;

        static object Value(Execution run, string name)
        {
            VariableSymbol v = run.Program.Variables.First(x => x.Name == name);
            return run.TryGetValue(v, out object value) ? value : "<not in scope>";
        }

        [Test]
        public void EditingALaterLineKeepsThePointerAndTheValues()
        {
            Level lv = new Level();
            Execution run = lv.Start("[Out] int o = 0\nint a = 1\nWaitFrame()\no = a + 1");
            run.Tick(0);
            run.Pause();
            Assert.That(Line(run), Is.EqualTo(3));
            lv.Edit(run, "[Out] int o = 0\nint a = 1\nWaitFrame()\no = a + 100");
            Assert.That(Line(run), Is.EqualTo(3));
            Assert.That(run.CurrentWait, Is.Not.Null);
            Assert.That(Value(run, "a"), Is.EqualTo(1));
            lv.Finish(run);
            Assert.That(run.GetOutputs()[0], Is.EqualTo(101));
        }

        [Test]
        public void EditedValuesSurviveTheRecompile()
        {
            Level lv = new Level();
            Execution run = lv.Start("[Out] int o = 0\nint a = 1\nWaitFrame()\no = a");
            run.Tick(0);
            run.Pause();
            run.SetValue(run.Program.Variables.First(v => v.Name == "a"), 42);
            lv.Edit(run, "[Out] int o = 0\nint a = 1\nWaitFrame()\no = a * 2");
            lv.Finish(run);
            Assert.That(run.GetOutputs()[0], Is.EqualTo(84));
        }

        [Test]
        public void ANewVariableAboveThePointerIsInitializedNow()
        {
            Level lv = new Level();
            Execution run = lv.Start("[Out] int o = 0\nint a = 3\nWaitFrame()\no = a");
            run.Tick(0);
            run.Pause();
            lv.Edit(run, "[Out] int o = 0\nint a = 3\nint b = a * 5\nWaitFrame()\no = a + b");
            Assert.That(Value(run, "b"), Is.EqualTo(15));
            Assert.That(Line(run), Is.EqualTo(4));
            lv.Finish(run);
            Assert.That(run.GetOutputs()[0], Is.EqualTo(18));
        }

        [Test]
        public void ANewVariableBelowThePointerStartsAtItsDefaultAndRunsLater()
        {
            Level lv = new Level();
            Execution run = lv.Start("[Out] int o = 0\nWaitFrame()\no = 1");
            run.Tick(0);
            run.Pause();
            lv.Edit(run, "[Out] int o = 0\nWaitFrame()\nint later = 7\no = later");
            Assert.That(Value(run, "later"), Is.EqualTo(0));
            lv.Finish(run);
            Assert.That(run.GetOutputs()[0], Is.EqualTo(7));
        }

        [Test]
        public void AChangedTypeResetsTheVariable()
        {
            Level lv = new Level();
            Execution run = lv.Start("[Out] string o = \"\"\nint x = 5\nWaitFrame()\no = \"\" + x");
            run.Tick(0);
            run.Pause();
            lv.Edit(run, "[Out] string o = \"\"\nfloat x = 2.5\nWaitFrame()\no = \"\" + x");
            Assert.That(Value(run, "x"), Is.EqualTo(2.5f));
            lv.Finish(run);
            Assert.That(run.GetOutputs()[0], Is.EqualTo("2.5"));
        }

        [Test]
        public void EditingTheWaitLineRunsItAgain()
        {
            Level lv = new Level();
            Execution run = lv.Start("WaitSeconds(100)\nLog(\"after\")");
            run.Tick(0);
            run.Tick(1);
            run.Pause();
            lv.Edit(run, "WaitSeconds(1)\nLog(\"after\")");
            Assert.That(run.CurrentWait, Is.Null);
            Assert.That(Line(run), Is.EqualTo(1));
            run.Continue();
            run.Tick(0); // starts the new 1 s wait
            run.Tick(1);
            Assert.That(lv.log, Is.EqualTo(new[] { "after" }));
        }

        [Test]
        public void DeletingThePointersStatementMovesToTheNextOne()
        {
            Level lv = new Level();
            Execution run = lv.Start("Log(\"a\")\nLog(\"b\")\nLog(\"c\")");
            run.Pause();
            run.Step(); // a
            Assert.That(Line(run), Is.EqualTo(2));
            lv.Edit(run, "Log(\"a\")\nLog(\"c\")");
            Assert.That(Line(run), Is.EqualTo(2));
            lv.Finish(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "a", "c" }));
        }

        [Test]
        public void InsideALoopThePointerStaysInTheSameIteration()
        {
            Level lv = new Level();
            Execution run = lv.Start("for (int i = 0; i < 4; i += 1)\n\tWaitFrame()\n\tLog(\"i\" + i)");
            run.Tick(0); // i = 0, waiting
            run.Tick(0); // logs i0, i = 1, waiting
            run.Tick(0); // logs i1, i = 2, waiting
            run.Pause();
            Assert.That(Value(run, "i"), Is.EqualTo(2));
            lv.Edit(run, "for (int i = 0; i < 4; i += 1)\n\tWaitFrame()\n\tLog(\"edited\" + i)");
            Assert.That(Value(run, "i"), Is.EqualTo(2));
            Assert.That(Line(run), Is.EqualTo(2));
            lv.Finish(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "i0", "i1", "edited2", "edited3" }));
        }

        [Test]
        public void RemovingTheLoopAroundThePointerKeepsItsStatement()
        {
            Level lv = new Level();
            Execution run = lv.Start("while (true)\n\tWaitFrame()\n\tLog(\"loop\")\nLog(\"end\")");
            run.Tick(0);
            run.Pause();
            lv.Edit(run, "WaitFrame()\nLog(\"loop\")\nLog(\"end\")");
            Assert.That(Line(run), Is.EqualTo(1));
            Assert.That(run.CurrentWait, Is.Not.Null);
            lv.Finish(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "loop", "end" }));
        }

        [Test]
        public void DeletingTheLastStatementOfALoopBodyGoesBackToTheLoop()
        {
            Level lv = new Level();
            Execution run = lv.Start("[Out] int n = 0\nfor (int i = 0; i < 3; i += 1)\n\tn += 1\n\tLog(\"x\")");
            run.Pause();
            run.Step(); // the [Out] row
            run.Step(); // for init
            run.Step(); // condition
            run.Step(); // n += 1 -> pointer on Log
            Assert.That(Line(run), Is.EqualTo(4));
            lv.Edit(run, "[Out] int n = 0\nfor (int i = 0; i < 3; i += 1)\n\tn += 1");
            Assert.That(Value(run, "i"), Is.EqualTo(0));
            lv.Finish(run);
            Assert.That(run.GetOutputs()[0], Is.EqualTo(3));
            Assert.That(lv.log, Is.Empty);
        }

        [Test]
        public void RenamingARowKeepsItsValue()
        {
            Level lv = new Level();
            CompiledScript first = lv.Compile("[In] int a = 0\n[Out] int o = 0\nWaitFrame()\no = a");
            Execution run = new Execution(first);
            run.Start(new object[] { 9 });
            run.Tick(0);
            run.Pause();
            lv.Edit(run, "[In] int count = 0\n[Out] int o = 0\nWaitFrame()\no = count * 2");
            lv.Finish(run);
            Assert.That(run.GetOutputs()[0], Is.EqualTo(18));
        }

        [Test]
        public void TasksFollowTheEdit()
        {
            Level lv = new Level();
            Execution run = lv.Start("ILight lamp = @Ref\ntask fx = fork\n\twhile (true)\n\t\tFlash(lamp, 1)\n\t\tWaitFrame()\nWaitSeconds(0.25)\nStop(fx)");
            run.Tick(0.1f);
            run.Pause();
            lv.Edit(run, "ILight lamp = @Ref\ntask fx = fork\n\twhile (true)\n\t\tFlash(lamp, 2)\n\t\tWaitFrame()\nWaitSeconds(0.25)\nStop(fx)");
            Assert.That(run.Tasks[0].IsRunning, Is.True);
            lv.Finish(run);
            Assert.That(lv.log.First(), Is.EqualTo("flash 1"));
            Assert.That(lv.log.Skip(1), Is.Not.Empty);
            Assert.That(lv.log.Skip(1).All(l => l == "flash 2"), Is.True, string.Join(",", lv.log));
        }

        [Test]
        public void RemovingAForkStopsItsTask()
        {
            Level lv = new Level();
            Execution run = lv.Start("task t = fork\n\tWaitSeconds(100)\nWaitFrame()\nLog(\"end\")");
            run.Tick(0);
            run.Pause();
            lv.Edit(run, "WaitFrame()\nLog(\"end\")");
            lv.Finish(run);
            Assert.That(run.Tasks[0].IsStopped, Is.True);
        }

        [Test]
        public void ARunThatIsNotRunningCarriesItsValuesOverAnEdit()
        {
            Level lv = new Level();
            Execution run = lv.Start("[Out] int o = 0\nint n\nn += 1\no = n");
            lv.Finish(run);
            Assert.That(run.Recompile(lv.Compile("[Out] int o = 0\nint n\nn += 2\no = n")), Is.True);
            run.Start();
            lv.Finish(run);
            Assert.That(run.GetOutputs()[0], Is.EqualTo(3));
        }

        [Test]
        public void RandomEditsWhilePausedNeverBreakTheRun()
        {
            Level lv = new Level();
            lv.lang.FindFunctions("Spawn")[0].Implement(a => Spawn((float)a[3]));
            Random rng = new System.Random(99);
            string baseText = DocExampleTests.WaveScript;
            int remapped = 0;
            for (int iteration = 0; iteration < 300; iteration++)
            {
                Execution run = new Execution(lv.Compile(baseText));
                run.Start();
                for (int t = rng.Next(40); t > 0 && run.Status == ExecutionStatus.Running; t--) run.Tick(0.3f);
                if (run.Status != ExecutionStatus.Running) continue;
                run.Pause();

                // Delete, duplicate or tweak a line, keep it if it still compiles.
                string[] lines = baseText.Split('\n');
                List<string> list = lines.ToList();
                int k = rng.Next(list.Count);
                switch (rng.Next(3))
                {
                    case 0: list.RemoveAt(k); break;
                    case 1: list.Insert(k, list[rng.Next(list.Count)]); break;
                    default: list[k] = list[k].Replace("1", "2"); break;
                }
                CompiledScript edited = CompiledScript.Compile(string.Join("\n", list), lv.lang, new CompileOptions { Kind = ScriptKind.Coroutine });
                if (edited == null) continue;
                Assert.DoesNotThrow(() => run.Recompile(edited));
                remapped++;
                run.Continue();
                for (int t = 0; t < 30 && run.Status == ExecutionStatus.Running; t++) run.Tick(0.3f);
                if (run.Error != null)
                    Assert.That(run.Error.Message, Does.Not.Contain("Internal").And.Not.Contain("could not follow"), run.Error.ToString());
            }
            Assert.That(remapped, Is.GreaterThan(30));
        }

        static System.Collections.IEnumerator Spawn(float gap)
        {
            yield return gap;
        }

        [Test]
        public void MovingThePointerBackRepeatsStatements()
        {
            Level lv = new Level();
            Execution run = lv.Start("Log(\"a\")\nLog(\"b\")\nLog(\"c\")");
            run.Pause();
            run.Step();
            run.Step(); // a, b
            Assert.That(run.MovePointer(run.StatementAtLine(1)), Is.True);
            lv.Finish(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "a", "b", "a", "b", "c" }));
        }

        [Test]
        public void MovingThePointerForwardSkipsStatementsAndAbandonsTheWait()
        {
            Level lv = new Level();
            Execution run = lv.Start("WaitSeconds(100)\nLog(\"skipped\")\nLog(\"c\")");
            run.Tick(0);
            run.Pause();
            Assert.That(run.MovePointer(run.StatementAtLine(3)), Is.True);
            Assert.That(run.CurrentWait, Is.Null);
            lv.Finish(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "c" }));
        }

        [Test]
        public void MovingThePointerIntoALoopBodyInitializesItsVariables()
        {
            Level lv = new Level();
            Execution run = lv.Start("[Out] int o = 0\nint start = 2\nLog(\"top\")\nfor (int i = start; i < 4; i += 1)\n\tint twice = i * 2\n\to += twice");
            run.Pause();
            run.Step(); // the [Out] row
            run.Step(); // int start = 2 (variables keep their values: a skipped declaration leaves default(T))
            Assert.That(run.MovePointer(run.StatementAtLine(6)), Is.True); // o += twice, inside the loop
            Assert.That(Value(run, "i"), Is.EqualTo(2));     // the loop variable is declared above: initialized
            Assert.That(Value(run, "start"), Is.EqualTo(2));
            Assert.That(Value(run, "twice"), Is.EqualTo(4));
            lv.Finish(run);
            Assert.That(run.GetOutputs()[0], Is.EqualTo(4 + 6));
            Assert.That(lv.log, Is.Empty); // "top" was skipped
        }

        [Test]
        public void ThePointerCantMoveIntoTheBlockOfAForkThatIsntRunning()
        {
            Level lv = new Level();
            Execution run = lv.Start("Log(\"top\")\ntask t = fork\n\tLog(\"in\")\nWaitAll(t)");
            run.Pause();
            Assert.That(run.StatementAtLine(3), Is.Null);
            Assert.That(run.MovePointer(run.StatementAtLine(4)), Is.True);
        }

        [Test]
        public void ARunningForksPointerMovesInsideItsBlock()
        {
            Level lv = new Level();
            Execution run = lv.Start("task t = fork\n\tLog(\"a\")\n\tWaitSeconds(100)\n\tLog(\"b\")\nWaitAll(t)\nLog(\"end\")");
            run.Tick(0); // t logs "a" and starts its wait
            run.Pause();
            Statement b = run.StatementAtLine(4);
            Assert.That(b, Is.Not.Null);
            Assert.That(run.MovePointer(b), Is.True);
            Assert.That(run.MovePointer(b), Is.False); // already there
            Assert.That(run.Tasks[0].Flow.Wait, Is.Null);
            lv.Finish(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "a", "b", "end" }));
        }

        [Test]
        public void AForkCantStartAgainWhileItRuns()
        {
            Level lv = new Level();
            Execution run = lv.Start("task t = fork\n\tWaitSeconds(100)\nLog(\"x\")\nWaitAll(t)");
            run.Tick(0);
            run.Pause();
            Assert.That(run.MovePointer(run.StatementAtLine(1)), Is.True);
            run.Continue();
            run.Tick(0);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Failed));
            Assert.That(run.Error.Message, Does.Contain("This fork is still running ('t')"));
            Assert.That(run.Error.Line, Is.EqualTo(1));
        }

        [Test]
        public void MovingIntoAForLoopWithoutItsVariableStartsTheFirstIteration()
        {
            Level lv = new Level();
            Execution run = lv.Start("Log(\"top\")\nfor (int i = 0; i < 2; i++)\n\tLog(\"i\" + i)");
            run.Pause();
            Assert.That(run.MovePointer(run.StatementAtLine(3)), Is.True);
            Assert.That(Value(run, "i"), Is.EqualTo(0));
            lv.Finish(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "i0", "i1" }));
        }

        [Test]
        public void ValuesCanBeSetAfterTheRunAndAfterReset()
        {
            Level lv = new Level();
            Execution run = lv.Start("[Out] int o = 1\nint k = 5\no = k");
            lv.Finish(run);
            VariableSymbol k = run.Program.Variables.First(x => x.Name == "k");
            VariableSymbol o = run.Program.Variables.First(x => x.Name == "o");
            run.SetValue(k, 7);
            run.SetValue(o, 9);
            Assert.That(run.TryGetShownValue(k, out object kv) ? kv : null, Is.EqualTo(7));
            Assert.That(run.GetOutputs()[0], Is.EqualTo(9));
            run.Reset();
            Assert.That(run.TryGetSlot(k, out _), Is.False);
            run.SetValue(k, 1); // kept for when its block is entered
            Assert.That(run.TryGetSlot(k, out object kept) ? kept : null, Is.EqualTo(1));
        }

        [Test]
        public void ADeclarationWithoutAValueKeepsWhatTheVariableHolds()
        {
            Level lv = new Level();
            Execution run = lv.Start("[Out] int o = 0\nWaitSeconds(100)\nint x\no = x");
            run.Tick(0); // waiting on line 2: x exists (default 0), its line hasn't run
            VariableSymbol x = run.Program.Variables.First(v => v.Name == "x");
            run.SetValue(x, 42);
            Assert.That(run.TryGetShownValue(x, out _), Is.False); // still undeclared
            run.Pause();
            Assert.That(run.MovePointer(run.StatementAtLine(3)), Is.True);
            lv.Finish(run);
            Assert.That(run.GetOutputs()[0], Is.EqualTo(42));
        }
        [Test]
        public void BlockVariablesKeepTheirValueAcrossIterations()
        {
            Level lv = new Level();
            Execution run = lv.Start("[Out] string s = \"\"\nfor (int i = 0; i < 3; i++)\n\tint n\n\tint z = 0\n\tn += 1\n\tz += 1\n\ts += \"\" + n + z + \" \"");
            lv.Finish(run);
            Assert.That(run.GetOutputs()[0], Is.EqualTo("11 21 31 ")); // n keeps counting, z = 0 resets
        }
        [Test]
        public void SettingARefDuringARunChangesItsValueAndWhatTheLineGives()
        {
            Level lv = new Level();
            Execution run = lv.Start("ILight a = @Ref\nWaitSeconds(100)\nFlash(a, 1)");
            run.Tick(0);
            VariableSymbol a = run.Program.Variables.First(x => x.Name == "a");
            Assert.That(run.TryGetShownValue(a, out object before) ? before : "none", Is.Null);
            var lamp = new object();
            run.SetRef(a, lamp);
            Assert.That(run.Refs["a"], Is.SameAs(lamp));
            Assert.That(run.TryGetShownValue(a, out object after) ? after : null, Is.SameAs(lamp));
        }

        [Test]
        public void LineMapPairsEditedLinesByPosition()
        {
            int[] map = LineMap.Map(new[] { "a", "b", "c", "d" }, new[] { "a", "x", "c", "y", "d" }, out bool[] same);
            Assert.That(map.Skip(1), Is.EqualTo(new[] { 1, 2, 3, 5 }));
            Assert.That(same.Skip(1), Is.EqualTo(new[] { true, false, true, true }));
        }
    }
}
