using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Tiny.Runtime;
using static Tiny.Compiler.Tests.RunUtil;

namespace Tiny.Compiler.Tests
{
    /// <summary>Coroutine runs: waits, ticks, pause, step and the per-frame budget.</summary>
    public class CoroutineTests
    {
        sealed class Level
        {
            public readonly LanguageSchema lang = TestUtil.LevelLang();
            public readonly List<string> log = [];
            public bool doorOpen;
            public float time;
            public int spawned;

            public Level()
            {
                lang.FindFunctions("Log")[0].Implement(a => { log.Add((string)a[0]); return null; });
                lang.FindFunctions("IsOpen")[0].Implement(a => doorOpen);
                lang.FindFunctions("Flash")[0].Implement(a => { log.Add("flash " + ValueText.Float((float)a[1])); return null; });
                lang.FindGlobal("time").Implement(() => time);
                // Spawn(point, enemy, count, gap): one enemy, then a gap of 'gap' seconds, 'count' times.
                lang.FindFunctions("Spawn")[0].Implement(a => SpawnRoutine((int)a[2], (float)a[3]));
                lang.FindFunctions("OpenSlowly")[0].Implement(a => OpenRoutine());
            }

            IEnumerator SpawnRoutine(int count, float gap)
            {
                for (int i = 0; i < count; i++)
                {
                    spawned++;
                    log.Add("spawn " + spawned);
                    if (i < count - 1) yield return gap;
                }
            }

            IEnumerator OpenRoutine()
            {
                log.Add("opening");
                yield return null;          // one frame
                yield return Nested();      // runs right away
                doorOpen = true;
                log.Add("open");
            }

            IEnumerator Nested()
            {
                log.Add("nested");
                yield return null;
            }

            public Execution Start(string source, params object[] inputs)
            {
                CompiledScript script = CompileOk(source, lang, ScriptKind.Coroutine);
                Execution run = new(script);
                run.Start(inputs.Length == 0 ? null : inputs);
                return run;
            }
        }

        static int Line(Execution run) => run.CurrentStatement?.Span.Line ?? -1;

        [Test]
        public void WaitSecondsCountsScaledTime()
        {
            Level lv = new();
            Execution run = lv.Start("Log(\"a\")\nwait Seconds(2)\nLog(\"b\")");
            run.Tick(0.016f);
            Assert.That(lv.log, Is.EqualTo(new[] { "a" }));
            Assert.That(run.CurrentWait, Is.InstanceOf<SecondsWait>());
            Assert.That(Line(run), Is.EqualTo(2)); // the pointer stays on the wait
            run.Tick(1.5f);
            Assert.That(run.CurrentWait.Progress, Is.EqualTo(0.75f).Within(1e-4f));
            Assert.That(run.CurrentWait.Text, Is.EqualTo("1.5 / 2 s"));
            Assert.That(lv.log, Has.Count.EqualTo(1));
            run.Tick(0.5f);
            Assert.That(lv.log, Is.EqualTo(new[] { "a", "b" }));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void ZeroOrNegativeSecondsDoNotWait()
        {
            Level lv = new();
            Execution run = lv.Start("wait Seconds(0)\nwait Seconds(-1)\nLog(\"done\")");
            run.Tick(0);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
            Assert.That(lv.log, Is.EqualTo(new[] { "done" }));
        }

        [Test]
        public void WaitFrameWaitsOneTick()
        {
            Level lv = new();
            Execution run = lv.Start("[Out] int frames = 0\nfor (int i = 0; i < 3; i += 1)\n\tframes += 1\n\twait Frame()");
            int ticks = 0;
            while (run.Status == ExecutionStatus.Running && ticks < 100)
            {
                run.Tick(0.016f);
                ticks++;
            }
            Assert.That(run.GetOutputs()[0], Is.EqualTo(3));
            Assert.That(ticks, Is.EqualTo(4)); // three waits, then the end
        }

        [Test]
        public void WaitUntilChecksEveryTick()
        {
            Level lv = new();
            Execution run = lv.Start("[In] IDoor door\nwait until IsOpen(door)\nLog(\"through\")");
            run.Tick(0.1f);
            run.Tick(0.1f);
            Assert.That(run.CurrentWait, Is.InstanceOf<UntilWait>());
            Assert.That(run.CurrentWait.Text, Is.EqualTo("false"));
            lv.doorOpen = true;
            run.Tick(0.1f);
            Assert.That(lv.log, Is.EqualTo(new[] { "through" }));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void WaitUntilAlreadyTrueDoesNotWait()
        {
            Level lv = new()
	            { doorOpen = true };
            Execution run = lv.Start("[In] IDoor door\nwait until IsOpen(door)\nLog(\"through\")");
            run.Tick(0);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void WaitUntilAtTheEndOfALoopSeesTheBlocksVariables()
        {
            Level lv = new();
            Execution run = lv.Start("[In] IDoor door\nint n = 0\nwhile (n < 1)\n\tbool shut = false\n\tn++\n\twait until !shut & IsOpen(door)\nLog(\"through\")");
            run.Tick(0.1f);
            run.Tick(0.1f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Running));
            lv.doorOpen = true;
            run.Tick(0.1f);
            Assert.That(lv.log, Is.EqualTo(new[] { "through" }));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void BlockingCoroutineCallRunsLikeUnity()
        {
            Level lv = new();
            Execution run = lv.Start("[In] IDoor door\nwait OpenSlowly(door)\nLog(\"after\")");
            run.Tick(0.016f); // runs until the coroutine's first yield
            Assert.That(lv.log, Is.EqualTo(new[] { "opening" }));
            Assert.That(run.CurrentWait, Is.InstanceOf<CoroutineWait>());
            run.Tick(0.016f); // resumes: nested runs right away until its yield
            Assert.That(lv.log, Is.EqualTo(new[] { "opening", "nested" }));
            run.Tick(0.016f); // nested ends, parent continues, coroutine ends, the script continues
            Assert.That(lv.log, Is.EqualTo(new[] { "opening", "nested", "open", "after" }));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void CoroutineYieldingSecondsWaits()
        {
            Level lv = new();
            Execution run = lv.Start("[In] ISpawnPoint p\n[In] IEnemy e\nwait Spawn(p, e, 3, 1)\nLog(\"all spawned\")");
            run.Tick(0.1f);
            Assert.That(lv.spawned, Is.EqualTo(1));
            run.Tick(0.5f);
            Assert.That(lv.spawned, Is.EqualTo(1));
            run.Tick(0.5f);
            Assert.That(lv.spawned, Is.EqualTo(2));
            run.Tick(1f);
            Assert.That(lv.spawned, Is.EqualTo(3));
            Assert.That(lv.log[lv.log.Count - 1], Is.EqualTo("all spawned"));
        }

        [Test]
        public void PauseFreezesTimeAndContinueResumes()
        {
            Level lv = new();
            Execution run = lv.Start("wait Seconds(1)\nLog(\"b\")");
            run.Tick(0.016f); // starts the wait: time counts from the next tick
            run.Tick(0.5f);
            run.Pause();
            Assert.That(run.IsPaused, Is.True);
            run.Tick(10f);
            Assert.That(((SecondsWait)run.CurrentWait).Elapsed, Is.EqualTo(0.5f));
            run.Continue();
            run.Tick(0.5f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void RemainingTimeCanBeEditedWhilePaused()
        {
            Level lv = new();
            Execution run = lv.Start("wait Seconds(10)\nLog(\"b\")");
            run.Tick(1f);
            run.Pause();
            ((SecondsWait)run.CurrentWait).Remaining = 0.25f;
            Assert.That(((SecondsWait)run.CurrentWait).Elapsed, Is.EqualTo(9.75f));
            run.Continue();
            run.Tick(0.3f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void StepWhilePausedRunsOneStatementAndStepsThroughWaits()
        {
            Level lv = new();
            Execution run = lv.Start("Log(\"a\")\nwait Seconds(0.25)\nLog(\"b\")\nwait Frame()\nLog(\"c\")");
            run.Pause();
            Assert.That(Line(run), Is.EqualTo(1));
            run.Step();
            Assert.That(lv.log, Is.EqualTo(new[] { "a" }));
            Assert.That(Line(run), Is.EqualTo(2));
            run.Step(); // starts the wait: the pointer stays on it
            Assert.That(run.CurrentWait, Is.Not.Null);
            Assert.That(Line(run), Is.EqualTo(2));
            run.Step(); // 0.1 s of the wait
            Assert.That(((SecondsWait)run.CurrentWait).Elapsed, Is.EqualTo(0.1f).Within(1e-5f));
            run.Step(); // 0.2 s
            Assert.That(Line(run), Is.EqualTo(2));
            run.Step(); // the last 0.05 s: the wait is over
            Assert.That(run.CurrentWait, Is.Null);
            Assert.That(Line(run), Is.EqualTo(3));
            Assert.That(lv.log, Is.EqualTo(new[] { "a" }));
            run.Step();
            run.Step();
            run.Step();
            run.Step();
            Assert.That(lv.log, Is.EqualTo(new[] { "a", "b", "c" }));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void StepOnABlockingCoroutineAdvancesIt()
        {
            Level lv = new();
            Execution run = lv.Start("[In] IDoor door\nwait OpenSlowly(door)\nLog(\"after\")");
            run.Pause();
            run.Step(); // the [In] row
            run.Step(); // starts it: runs to its first yield
            Assert.That(lv.log, Is.EqualTo(new[] { "opening" }));
            run.Step();
            Assert.That(lv.log, Is.EqualTo(new[] { "opening", "nested" }));
            run.Step();
            Assert.That(lv.log, Is.EqualTo(new[] { "opening", "nested", "open" }));
            Assert.That(run.CurrentWait, Is.Null);
        }

        [Test]
        public void LoopWithoutWaitYieldsInsteadOfFreezing()
        {
            Level lv = new();
            CompiledScript script = CompileOk("[Out] int n = 0\nwhile (true)\n\tn += 1", lv.lang, ScriptKind.Coroutine);
            Execution run = new(script, new()
	            { maxStepsPerTick = 100 });
            run.Start();
            run.Tick(0.016f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Running));
            int after1 = (int)run.GetOutputs()[0];
            run.Tick(0.016f);
            Assert.That((int)run.GetOutputs()[0], Is.GreaterThan(after1));
            Assert.That(after1, Is.EqualTo(49)); // 100 steps: the [Out] row, 50 conditions + 49 bodies
            run.Stop();
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Stopped));
        }

        [Test]
        public void TimeAndWaitsInALoop()
        {
            Level lv = new();
            Execution run = lv.Start("[Out] float took = 0\n[Ref] ILight lamp\nfloat start = time\nfor (int i = 1; i <= 3; i += 1)\n\tFlash(lamp, i)\n\twait Seconds(0.5)\ntook = time - start");
            int ticks = 0;
            while (run.Status == ExecutionStatus.Running && ticks < 1000)
            {
                lv.time += 0.1f;
                run.Tick(0.1f);
                ticks++;
            }
            Assert.That(lv.log, Is.EqualTo(new[] { "flash 1", "flash 2", "flash 3" }));
            Assert.That((float)run.GetOutputs()[0], Is.EqualTo(1.5f).Within(0.25f));
        }

        [Test]
        public void StoppingClearsTheWait()
        {
            Level lv = new();
            Execution run = lv.Start("wait Seconds(5)");
            run.Tick(1);
            run.Stop();
            Assert.That(run.CurrentWait, Is.Null);
            Assert.That(run.Tick(1), Is.EqualTo(ExecutionStatus.Stopped));
        }

        [Test]
        public void HostCoroutineExceptionIsARuntimeError()
        {
            Level lv = new();
            lv.lang.FindFunctions("OpenSlowly")[0].Implement(a => Throwing());
            Execution run = lv.Start("[In] IDoor door\nwait OpenSlowly(door)");
            run.Tick(0.1f);
            run.Tick(0.1f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Failed));
            Assert.That(run.Error.message, Does.Contain("'OpenSlowly' failed"));
            Assert.That(run.Error.Line, Is.EqualTo(2));
        }

        static IEnumerator Throwing()
        {
            yield return null;
            throw new System.InvalidOperationException("boom");
        }

        [Test]
        public void WaitAllAndWaitAnyOnFinishedTasksDoNotWait()
        {
            Level lv = new();
            Execution run = lv.Start("task a\ntask b\nwait all a, b\nwait any a\nLog(\"x\")");
            run.Tick(0);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void WaitsThroughTheTickApiOnlyInACoroutineRun()
        {
            Level lv = new();
            CompiledScript script = CompileOk("Log(\"a\")\nwait Seconds(1)", lv.lang, ScriptKind.Coroutine);
            MethodResult r = MethodRunner.Run(script);
            Assert.That(r.status, Is.EqualTo(ExecutionStatus.Failed));
            Assert.That(r.error.message, Does.Contain("only a TinyCoroutine can run it"));
        }
    }
}
