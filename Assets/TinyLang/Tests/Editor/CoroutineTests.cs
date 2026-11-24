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
            public readonly LanguageSchema Lang = TestUtil.LevelLang();
            public readonly List<string> Log = new List<string>();
            public bool DoorOpen;
            public float Time;
            public int Spawned;

            public Level()
            {
                Lang.FindFunctions("Log")[0].Implement(a => { Log.Add((string)a[0]); return null; });
                Lang.FindFunctions("IsOpen")[0].Implement(a => DoorOpen);
                Lang.FindFunctions("Flash")[0].Implement(a => { Log.Add("flash " + ValueText.Float((float)a[1])); return null; });
                Lang.FindGlobal("time").Implement(() => Time);
                // Spawn(point, enemy, count, gap): one enemy, then a gap of 'gap' seconds, 'count' times.
                Lang.FindFunctions("Spawn")[0].Implement(a => SpawnRoutine((int)a[2], (float)a[3]));
                Lang.FindFunctions("OpenSlowly")[0].Implement(a => OpenRoutine());
            }

            IEnumerator SpawnRoutine(int count, float gap)
            {
                for (int i = 0; i < count; i++)
                {
                    Spawned++;
                    Log.Add("spawn " + Spawned);
                    if (i < count - 1) yield return gap;
                }
            }

            IEnumerator OpenRoutine()
            {
                Log.Add("opening");
                yield return null;          // one frame
                yield return Nested();      // runs right away
                DoorOpen = true;
                Log.Add("open");
            }

            IEnumerator Nested()
            {
                Log.Add("nested");
                yield return null;
            }

            public Execution Start(string source, params object[] inputs)
            {
                CompiledScript script = CompileOk(source, Lang, ScriptKind.Coroutine);
                var run = new Execution(script);
                run.Start(inputs.Length == 0 ? null : inputs);
                return run;
            }
        }

        static int Line(Execution run) => run.CurrentStatement?.Span.Line ?? -1;

        [Test]
        public void WaitSecondsCountsScaledTime()
        {
            var lv = new Level();
            Execution run = lv.Start("Log(\"a\")\nWaitSeconds(2)\nLog(\"b\")");
            run.Tick(0.016f);
            Assert.That(lv.Log, Is.EqualTo(new[] { "a" }));
            Assert.That(run.CurrentWait.Kind, Is.EqualTo(WaitKind.Seconds));
            Assert.That(Line(run), Is.EqualTo(2)); // the pointer stays on the wait
            run.Tick(1.5f);
            Assert.That(run.CurrentWait.Progress, Is.EqualTo(0.75f).Within(1e-4f));
            Assert.That(run.CurrentWait.Text, Is.EqualTo("1.5 / 2 s"));
            Assert.That(lv.Log, Has.Count.EqualTo(1));
            run.Tick(0.5f);
            Assert.That(lv.Log, Is.EqualTo(new[] { "a", "b" }));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void ZeroOrNegativeSecondsDoNotWait()
        {
            var lv = new Level();
            Execution run = lv.Start("WaitSeconds(0)\nWaitSeconds(-1)\nLog(\"done\")");
            run.Tick(0);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
            Assert.That(lv.Log, Is.EqualTo(new[] { "done" }));
        }

        [Test]
        public void WaitFrameWaitsOneTick()
        {
            var lv = new Level();
            Execution run = lv.Start("[Out] int frames = 0\nfor (int i = 0; i < 3; i += 1) {\n  frames += 1\n  WaitFrame()\n}");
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
            var lv = new Level();
            Execution run = lv.Start("[In] IDoor door = @UniRef\nWaitUntil(IsOpen(door))\nLog(\"through\")");
            run.Tick(0.1f);
            run.Tick(0.1f);
            Assert.That(run.CurrentWait.Kind, Is.EqualTo(WaitKind.Until));
            Assert.That(run.CurrentWait.Text, Is.EqualTo("false"));
            lv.DoorOpen = true;
            run.Tick(0.1f);
            Assert.That(lv.Log, Is.EqualTo(new[] { "through" }));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void WaitUntilAlreadyTrueDoesNotWait()
        {
            var lv = new Level { DoorOpen = true };
            Execution run = lv.Start("[In] IDoor door = @UniRef\nWaitUntil(IsOpen(door))\nLog(\"through\")");
            run.Tick(0);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void BlockingCoroutineCallRunsLikeUnity()
        {
            var lv = new Level();
            Execution run = lv.Start("[In] IDoor door = @UniRef\nOpenSlowly(door)\nLog(\"after\")");
            run.Tick(0.016f); // runs until the coroutine's first yield
            Assert.That(lv.Log, Is.EqualTo(new[] { "opening" }));
            Assert.That(run.CurrentWait.Kind, Is.EqualTo(WaitKind.Coroutine));
            run.Tick(0.016f); // resumes: nested runs right away until its yield
            Assert.That(lv.Log, Is.EqualTo(new[] { "opening", "nested" }));
            run.Tick(0.016f); // nested ends, parent continues, coroutine ends, the script continues
            Assert.That(lv.Log, Is.EqualTo(new[] { "opening", "nested", "open", "after" }));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void CoroutineYieldingSecondsWaits()
        {
            var lv = new Level();
            Execution run = lv.Start("[In] ISpawnPoint p = @UniRef\n[In] IEnemy e = @UniRef\nSpawn(p, e, 3, 1)\nLog(\"all spawned\")");
            run.Tick(0.1f);
            Assert.That(lv.Spawned, Is.EqualTo(1));
            run.Tick(0.5f);
            Assert.That(lv.Spawned, Is.EqualTo(1));
            run.Tick(0.5f);
            Assert.That(lv.Spawned, Is.EqualTo(2));
            run.Tick(1f);
            Assert.That(lv.Spawned, Is.EqualTo(3));
            Assert.That(lv.Log[lv.Log.Count - 1], Is.EqualTo("all spawned"));
        }

        [Test]
        public void PauseFreezesTimeAndContinueResumes()
        {
            var lv = new Level();
            Execution run = lv.Start("WaitSeconds(1)\nLog(\"b\")");
            run.Tick(0.016f); // starts the wait: time counts from the next tick
            run.Tick(0.5f);
            run.Pause();
            Assert.That(run.IsPaused, Is.True);
            run.Tick(10f);
            Assert.That(run.CurrentWait.Elapsed, Is.EqualTo(0.5f));
            run.Continue();
            run.Tick(0.5f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void RemainingTimeCanBeEditedWhilePaused()
        {
            var lv = new Level();
            Execution run = lv.Start("WaitSeconds(10)\nLog(\"b\")");
            run.Tick(1f);
            run.Pause();
            run.CurrentWait.Remaining = 0.25f;
            Assert.That(run.CurrentWait.Elapsed, Is.EqualTo(9.75f));
            run.Continue();
            run.Tick(0.3f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void StepWhilePausedRunsOneStatementAndSkipsWaits()
        {
            var lv = new Level();
            Execution run = lv.Start("Log(\"a\")\nWaitSeconds(5)\nLog(\"b\")\nWaitFrame()\nLog(\"c\")");
            run.Pause();
            Assert.That(Line(run), Is.EqualTo(1));
            run.Step();
            Assert.That(lv.Log, Is.EqualTo(new[] { "a" }));
            Assert.That(Line(run), Is.EqualTo(2));
            run.Step(); // starts the wait: the pointer stays on it
            Assert.That(run.CurrentWait, Is.Not.Null);
            Assert.That(Line(run), Is.EqualTo(2));
            run.Step(); // finishes the wait
            Assert.That(run.CurrentWait, Is.Null);
            Assert.That(Line(run), Is.EqualTo(3));
            Assert.That(lv.Log, Is.EqualTo(new[] { "a" }));
            run.Step();
            run.Step();
            run.Step();
            run.Step();
            Assert.That(lv.Log, Is.EqualTo(new[] { "a", "b", "c" }));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void StepOnABlockingCoroutineAdvancesIt()
        {
            var lv = new Level();
            Execution run = lv.Start("[In] IDoor door = @UniRef\nOpenSlowly(door)\nLog(\"after\")");
            run.Pause();
            run.Step(); // starts it: runs to its first yield
            Assert.That(lv.Log, Is.EqualTo(new[] { "opening" }));
            run.Step();
            Assert.That(lv.Log, Is.EqualTo(new[] { "opening", "nested" }));
            run.Step();
            Assert.That(lv.Log, Is.EqualTo(new[] { "opening", "nested", "open" }));
            Assert.That(run.CurrentWait, Is.Null);
        }

        [Test]
        public void LoopWithoutWaitYieldsInsteadOfFreezing()
        {
            var lv = new Level();
            CompiledScript script = CompileOk("[Out] int n = 0\nwhile (true) {\n  n += 1\n}", lv.Lang, ScriptKind.Coroutine);
            var run = new Execution(script, new ExecutionOptions { MaxStepsPerTick = 100 });
            run.Start();
            run.Tick(0.016f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Running));
            int after1 = (int)run.GetOutputs()[0];
            run.Tick(0.016f);
            Assert.That((int)run.GetOutputs()[0], Is.GreaterThan(after1));
            Assert.That(after1, Is.EqualTo(50)); // 100 steps: 50 conditions + 50 bodies
            run.Stop();
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Stopped));
        }

        [Test]
        public void TimeAndWaitsInALoop()
        {
            var lv = new Level();
            Execution run = lv.Start("[Out] float took = 0\nILight lamp = @UniRef\nfloat start = time\nfor (int i = 1; i <= 3; i += 1) {\n  Flash(lamp, i)\n  WaitSeconds(0.5)\n}\ntook = time - start");
            int ticks = 0;
            while (run.Status == ExecutionStatus.Running && ticks < 1000)
            {
                lv.Time += 0.1f;
                run.Tick(0.1f);
                ticks++;
            }
            Assert.That(lv.Log, Is.EqualTo(new[] { "flash 1", "flash 2", "flash 3" }));
            Assert.That((float)run.GetOutputs()[0], Is.EqualTo(1.5f).Within(0.25f));
        }

        [Test]
        public void StoppingClearsTheWait()
        {
            var lv = new Level();
            Execution run = lv.Start("WaitSeconds(5)");
            run.Tick(1);
            run.Stop();
            Assert.That(run.CurrentWait, Is.Null);
            Assert.That(run.Tick(1), Is.EqualTo(ExecutionStatus.Stopped));
        }

        [Test]
        public void HostCoroutineExceptionIsARuntimeError()
        {
            var lv = new Level();
            lv.Lang.FindFunctions("OpenSlowly")[0].Implement(a => Throwing());
            Execution run = lv.Start("[In] IDoor door = @UniRef\nOpenSlowly(door)");
            run.Tick(0.1f);
            run.Tick(0.1f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Failed));
            Assert.That(run.Error.Message, Does.Contain("'OpenSlowly' failed"));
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
            var lv = new Level();
            Execution run = lv.Start("task a\ntask b\nWaitAll(a, b)\nWaitAny(a)\nLog(\"x\")");
            run.Tick(0);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void WaitsThroughTheTickApiOnlyInACoroutineRun()
        {
            var lv = new Level();
            CompiledScript script = CompileOk("Log(\"a\")\nWaitSeconds(1)", lv.Lang, ScriptKind.Coroutine);
            MethodResult r = MethodRunner.Run(script);
            Assert.That(r.Status, Is.EqualTo(ExecutionStatus.Failed));
            Assert.That(r.Error.Message, Does.Contain("only a TinyCoroutine can run it"));
        }
    }
}
