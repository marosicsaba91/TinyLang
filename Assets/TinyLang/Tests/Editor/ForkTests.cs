using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Tiny.Runtime;
using static Tiny.Compiler.Tests.RunUtil;

namespace Tiny.Compiler.Tests
{
    /// <summary>fork, tasks, WaitAll / WaitAny, Stop, Progress and the doc's wave script (section 5.4).</summary>
    public class ForkTests
    {
        sealed class Level
        {
            public readonly LanguageSchema lang = TestUtil.LevelLang();
            public readonly List<string> log = new();
            public float time;
            public int spawned;

            public Level()
            {
                lang.FindFunctions("Log")[0].Implement(a => { log.Add((string)a[0]); return null; });
                lang.FindFunctions("IsOpen")[0].Implement(a => false);
                lang.FindFunctions("Flash")[0].Implement(a => { log.Add("flash " + ValueText.Float((float)a[1]) + " @" + ValueText.Float(time)); return null; });
                lang.FindGlobal("time").Implement(() => time);
                lang.FindFunctions("Spawn")[0].Implement(a => SpawnRoutine((int)a[2], (float)a[3]));
                lang.FindFunctions("OpenSlowly")[0].Implement(a => null);
            }

            IEnumerator SpawnRoutine(int count, float gap)
            {
                for (int i = 0; i < count; i++)
                {
                    spawned++;
                    if (i < count - 1) yield return gap;
                }
            }

            public Execution Start(string source, params object[] inputs)
            {
                CompiledScript script = CompileOk(source, lang, ScriptKind.Coroutine);
                Execution run = new(script);
                run.Start(inputs.Length == 0 ? null : inputs);
                return run;
            }

            /// <summary>Ticks with a fixed delta until the run ends; returns the number of ticks.</summary>
            public int RunAll(Execution run, float dt = 0.1f, int max = 100_000)
            {
                int ticks = 0;
                while (run.Status == ExecutionStatus.Running && ticks < max)
                {
                    run.Tick(dt);
                    time += dt;
                    ticks++;
                }
                return ticks;
            }
        }

        const string spawners = "in ISpawnPoint p\nin IEnemy e\n";

        [Test]
        public void ForkedCallsRunInParallel()
        {
            Level lv = new();
            Execution run = lv.Start(spawners + "task a = fork\n\twait Spawn(p, e, 3, 1)\ntask b = fork\n\twait Spawn(p, e, 3, 1)\nwait all a, b\nLog(\"done\")");
            run.Tick(0);
            Assert.That(lv.spawned, Is.EqualTo(2)); // both started at once
            Assert.That(run.Tasks.Count, Is.EqualTo(2));
            run.Tick(1);
            Assert.That(lv.spawned, Is.EqualTo(4));
            run.Tick(1);
            Assert.That(lv.spawned, Is.EqualTo(6));
            run.Tick(0);
            Assert.That(lv.log, Is.EqualTo(new[] { "done" }));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void ForkBlockRunsUntilStopped()
        {
            Level lv = new();
            Execution run = lv.Start("link ILight alarm\ntask fx = fork\n\twhile (true)\n\t\tFlash(alarm, 1)\n\t\twait Seconds(1.5)\nwait Seconds(4)\nstop fx\nLog(\"stopped\")");
            lv.RunAll(run, 0.5f);
            Assert.That(lv.log.Count(l => l.StartsWith("flash")), Is.EqualTo(3));
            Assert.That(lv.log.Last(), Is.EqualTo("stopped"));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
            Assert.That(run.Tasks[0].IsFinished, Is.True);
            Assert.That(run.Tasks[0].Progress, Is.EqualTo(1f));
            Assert.That(run.Tasks[0].StatusText, Is.EqualTo("fx: done"));
        }

        [Test]
        public void ReturnStopsTheTasks()
        {
            Level lv = new();
            Execution run = lv.Start("link ILight alarm\nfork\n\twhile (true)\n\t\tFlash(alarm, 1)\n\t\twait Seconds(1)\nwait Seconds(1.5)\nreturn\nLog(\"after\")");
            lv.RunAll(run, 0.5f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
            Assert.That(run.Tasks[0].IsFinished, Is.True);
            Assert.That(lv.log.Count(l => l.StartsWith("flash")), Is.EqualTo(2));
            Assert.That(lv.log, Does.Not.Contain("after"));
        }

        [Test]
        public void ReturnInAForkEndsTheWholeRun()
        {
            Level lv = new();
            Execution run = lv.Start("fork\n\twait Seconds(1)\n\treturn\nwait Seconds(5)\nLog(\"main end\")");
            int ticks = lv.RunAll(run, 0.5f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
            Assert.That(ticks, Is.LessThan(5));
            Assert.That(lv.log, Is.Empty);
        }

        [Test]
        public void TheRunWaitsForItsTasks()
        {
            Level lv = new();
            Execution run = lv.Start("fork\n\twait Seconds(2)\nLog(\"main end\")");
            run.Tick(0.1f);
            Assert.That(lv.log, Is.EqualTo(new[] { "main end" }));
            Assert.That(run.main.IsFinished, Is.True);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Running));
            run.Tick(1f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Running));
            run.Tick(1f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void FlowsTakeTurnsOneStatementAtATime()
        {
            Level lv = new();
            Execution run = lv.Start("fork\n\tLog(\"t1\")\n\tLog(\"t2\")\nLog(\"m1\")\nLog(\"m2\")");
            run.Tick(0);
            Assert.That(lv.log, Is.EqualTo(new[] { "m1", "t1", "m2", "t2" }));
        }

        [Test]
        public void EachIterationsTaskKeepsItsOwnBlockVariables()
        {
            Level lv = new();
            Execution run = lv.Start("for (int i = 0; i < 3; i += 1)\n\tint c = i * 10\n\ttask t = fork\n\t\twait Frame()\n\t\tLog(\"\" + c + \"/\" + i)\n\twait all t");
            lv.RunAll(run);
            Assert.That(lv.log, Is.EquivalentTo(new[] { "0/0", "10/1", "20/2" }));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void TasksShareTopLevelVariables()
        {
            Level lv = new();
            Execution run = lv.Start("out int n = 0\nint step = 5\ntask t = fork\n\twait Frame()\n\tn += step\ntask u = fork\n\tn += 1\nwait all t, u\nn *= 10");
            lv.RunAll(run);
            Assert.That(run.GetOutputs()[0], Is.EqualTo(60));
        }

        [Test]
        public void WaitAllTakesAListOfTasks()
        {
            Level lv = new();
            Execution run = lv.Start("out int n = 0\ntask a = fork wait Seconds(0.25)\ntask b = fork wait Seconds(0.45)\nlist<task> all = [a, b]\nfloat p = wait all all\nn = 1");
            run.Tick(0);
            run.Tick(0.1f);
            Assert.That(run.CurrentWait.Progress, Is.EqualTo((0.4f + 0.1f / 0.45f) / 2).Within(1e-4f));
            lv.RunAll(run);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
            Assert.That(run.GetOutputs()[0], Is.EqualTo(1));
        }

        [Test]
        public void WaitAnyTakesAListOfTasks()
        {
            Level lv = new();
            Execution run = lv.Start("out int n = 0\ntask a = fork wait Seconds(0.25)\ntask b = fork wait Seconds(5)\nlist<task> all = [a, b]\nwait any all\nn = IsRunning(b) ? 1 : 2\nstop b");
            lv.RunAll(run);
            Assert.That(run.GetOutputs()[0], Is.EqualTo(1));
            Assert.That(lv.time, Is.LessThan(1));
        }

        [Test]
        public void StopTakesListsAndTasksTogether()
        {
            Level lv = new();
            Execution run = lv.Start("task a = fork wait Seconds(5)\ntask b = fork wait Seconds(5)\ntask c = fork wait Seconds(5)\nlist<task> some = [a, b]\nwait Frame()\nstop some, c\nwait all a, b, c");
            lv.RunAll(run);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
            Assert.That(lv.time, Is.LessThan(1));
        }

        [Test]
        public void WaitAllOfAnEmptyListDoesNotWait()
        {
            Level lv = new();
            Execution run = lv.Start("list<task> none = []\nwait all none\nLog(\"done\")");
            run.Tick(0);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void ATasksOwnVariablesAreSeparateFromOtherTasks()
        {
            Level lv = new();
            Execution run = lv.Start("for (int i = 1; i <= 2; i += 1)\n\ttask t = fork\n\t\tint mine = i * 100\n\t\twait Frame()\n\t\tmine += 1\n\t\tLog(\"\" + mine)\n\twait all t");
            lv.RunAll(run);
            Assert.That(lv.log, Is.EquivalentTo(new[] { "101", "201" }));
        }

        [Test]
        public void StatusTextAndProgress()
        {
            Level lv = new();
            Execution run = lv.Start("task t = fork\n\tLog(\"a\")\n\tprog = wait Seconds(2)\n\tLog(\"b\")\nwait all t");
            run.Tick(0); // forks, then t logs "a" and starts its wait
            ForkTask t = run.Tasks[0];
            Assert.That(t.UsesProgress, Is.True);
            run.Tick(1f);
            Assert.That(t.StatusText, Is.EqualTo("t: 2/3 · wait Seconds 1.0/2 s"));
            Assert.That(t.Progress, Is.EqualTo(0.5f).Within(1e-4f)); // what the block set its progress to
            Assert.That(run.CurrentWait, Is.InstanceOf<JoinWait>());
            Assert.That(run.CurrentWait.Progress, Is.EqualTo(t.Progress).Within(1e-4f));
            run.Tick(1f);
            Assert.That(t.StatusText, Is.EqualTo("t: done"));
            Assert.That(t.Progress, Is.EqualTo(1f));
            Assert.That(ValueText.Of(t, TinyType.task), Is.EqualTo("t: done"));
        }

        [Test]
        public void ForkedCallStatusText()
        {
            Level lv = new();
            Execution run = lv.Start("task timer = fork\n\tprog = wait Seconds(4)\nwait all timer");
            run.Tick(0);
            run.Tick(1f);
            Assert.That(run.Tasks[0].StatusText, Is.EqualTo("timer: wait Seconds 1.0/4 s"));
            Assert.That(run.Tasks[0].Progress, Is.EqualTo(0.25f));
        }

        [Test]
        public void StoppingAWaitEndsItsCSharpCoroutine()
        {
            Level lv = new();
            bool cleaned = false;
            lv.lang.FindFunctions("Spawn")[0].Implement(a => Endless(() => cleaned = true));
            Execution run = lv.Start(spawners + "task t = fork\n\twait Spawn(p, e, 1, 0)\nwait Frame()\nstop t");
            run.Tick(0);
            Assert.That(cleaned, Is.False);
            lv.RunAll(run);
            Assert.That(cleaned, Is.True);
        }

        static IEnumerator Endless(System.Action cleanUp)
        {
            try
            {
                while (true) yield return null;
            }
            finally
            {
                cleanUp();
            }
        }

        [Test]
        public void AcSharpCoroutineCanReportItsProgress()
        {
            Level lv = new();
            lv.lang.FindFunctions("Spawn")[0].Implement(a => Reporting((int)a[2]));
            Execution run = lv.Start(spawners + "task t = fork\n\tprog = wait Spawn(p, e, 4, 0)\nwait all t");
            run.Tick(0); // forks: the coroutine reports 0 and waits a frame
            Assert.That(run.Tasks[0].Progress, Is.EqualTo(0f));
            run.Tick(0.1f);
            Assert.That(run.Tasks[0].Progress, Is.EqualTo(0.25f));
            Assert.That(run.CurrentWait.Progress, Is.EqualTo(0.25f));
            lv.RunAll(run);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void WaitsGiveTheirProgressAndTheStatementRunsAgainEachFrame()
        {
            Level lv = new();
            Execution run = lv.Start("task pulse = fork\n\tfor (int i = 0; i < 4; i++)\n\t\tprog = (wait Seconds(1) + i) / 4\nwait all pulse\nLog(\"done\")");
            run.Tick(0);
            ForkTask pulse = run.Tasks[0];
            Assert.That(pulse.Progress, Is.EqualTo(0f));
            run.Tick(0.5f);
            Assert.That(pulse.Progress, Is.EqualTo(0.125f).Within(1e-4f));
            run.Tick(0.5f); // the first wait ends (1/4), the second starts at 0
            Assert.That(pulse.Progress, Is.EqualTo(0.25f).Within(1e-4f));
            run.Tick(1.5f);
            Assert.That(pulse.Progress, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(run.CurrentWait.Progress, Is.EqualTo(0.5f).Within(1e-4f)); // WaitAll: its task's progress
            lv.RunAll(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "done" }));
            Assert.That(pulse.Progress, Is.EqualTo(1f));
        }

        [Test]
        public void MainProgressAndAWaitWithNothingToWaitFor()
        {
            Level lv = new();
            Execution run = lv.Start("float a = wait Seconds(0)\nLog(\"a \" + a)\nprog = wait Seconds(2) / 2\nLog(\"p \" + prog)");
            Assert.That(run.Program.script.UsesProgress, Is.True);
            run.Tick(0);
            Assert.That(lv.log, Is.EqualTo(new[] { "a 1" }));
            run.Tick(1f);
            Assert.That(run.Progress, Is.EqualTo(0.25f).Within(1e-4f));
            lv.RunAll(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "a 1", "p 0.5" }));
        }

        [Test]
        public void ATaskWithoutProgressIsZeroUntilItEnds()
        {
            Level lv = new();
            Execution run = lv.Start("task t = fork\n\twait Seconds(2)\nwait all t");
            run.Tick(0);
            run.Tick(1f);
            Assert.That(run.Tasks[0].UsesProgress, Is.False);
            Assert.That(run.Tasks[0].Progress, Is.EqualTo(0f));
            lv.RunAll(run);
            Assert.That(run.Tasks[0].Progress, Is.EqualTo(1f));
        }

        static IEnumerator Reporting(int count)
        {
            for (int i = 0; i < count; i++)
            {
                yield return ProgressReport.Of(i / (float)count);
                yield return null;
            }
        }

        [Test]
        public void IsRunningTaskAsBoolAndStringConcat()
        {
            Level lv = new();
            Execution run = lv.Start("task t = fork\n\twait Seconds(1)\nLog(\"running \" + IsRunning(t) + \" done \" + (t & true))\nwait until t\nLog(\"running \" + IsRunning(t) + \" \" + t)");
            lv.RunAll(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "running true done false", "running false t: done" }));
        }

        [Test]
        public void WaitAnyAndARace()
        {
            Level lv = new();
            Execution run = lv.Start("task slow = fork\n\twait Seconds(3)\ntask quick = fork\n\twait Seconds(1)\nwait any slow, quick\nLog(IsRunning(slow) ? \"quick won\" : \"slow won\")\nstop slow, quick");
            int ticks = lv.RunAll(run, 0.5f);
            Assert.That(lv.log, Is.EqualTo(new[] { "quick won" }));
            Assert.That(ticks, Is.LessThan(5));
            Assert.That(run.Tasks[0].IsFinished, Is.True);
        }

        [Test]
        public void StoppingTheRunStopsItsTasks()
        {
            Level lv = new();
            Execution run = lv.Start("task t = fork\n\twait Seconds(10)\nwait Seconds(10)");
            run.Tick(0);
            run.Stop();
            Assert.That(run.Tasks[0].IsRunning, Is.False);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Stopped));
        }

        [Test]
        public void RestartForgetsTheOldTasks()
        {
            Level lv = new();
            Execution run = lv.Start("task t = fork\n\twait Seconds(10)");
            run.Tick(0);
            ForkTask old = run.Tasks[0];
            run.Start();
            Assert.That(old.IsRunning, Is.False);
            run.Tick(0);
            Assert.That(run.Tasks.Count, Is.EqualTo(1));
            Assert.That(run.Tasks[0], Is.Not.SameAs(old));
        }

        [Test]
        public void ErrorInATaskFailsTheRunAtTheTasksLine()
        {
            Level lv = new();
            Execution run = lv.Start("int zero = 0\nfork\n\twait Frame()\n\tint x = 1 / zero\nwait Seconds(5)");
            lv.RunAll(run);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Failed));
            Assert.That(run.Error.Line, Is.EqualTo(4));
        }

        [Test]
        public void StepMovesEveryFlowByOneStatement()
        {
            Level lv = new();
            Execution run = lv.Start("fork\n\tLog(\"t1\")\n\tLog(\"t2\")\nLog(\"m1\")\nLog(\"m2\")");
            run.Pause();
            run.Step(); // main: the fork
            Assert.That(run.Tasks.Count, Is.EqualTo(1));
            Assert.That(lv.log, Is.Empty);
            run.Step(); // main: m1, task: t1
            Assert.That(lv.log, Is.EqualTo(new[] { "m1", "t1" }));
            run.Step();
            Assert.That(lv.log, Is.EqualTo(new[] { "m1", "t1", "m2", "t2" }));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void ForkedTasksArePausedWithTheRun()
        {
            Level lv = new();
            Execution run = lv.Start("task t = fork\n\twait Seconds(1)\nwait all t");
            run.Tick(0);
            run.Pause();
            run.Tick(5);
            Assert.That(run.Tasks[0].IsRunning, Is.True);
            run.Continue();
            run.Tick(1);
            run.Tick(0);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void TheDocsWaveScriptRunsToTheEnd()
        {
            Level lv = new();
            Execution run = lv.Start(DocExampleTests.WaveScript);
            int ticks = lv.RunAll(run, 0.1f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished), run.Error?.ToString());
            object[] outputs = run.GetOutputs();
            // Waves of 14, 18 and 22 enemies on two sides, plus two brutes in the final wave.
            Assert.That(outputs[1], Is.EqualTo(110));
            Assert.That(lv.spawned, Is.EqualTo(2 * (14 + 18 + 22) + 4));
            Assert.That((float)outputs[0], Is.GreaterThan(10f));
            Assert.That(lv.log.Count(l => l.StartsWith("Wave ")), Is.EqualTo(3));
            Assert.That(lv.log.Count(l => l.StartsWith("Brute side first: ")), Is.EqualTo(1));
            Assert.That(lv.log.Count(l => l.StartsWith("flash 2")), Is.GreaterThan(5)); // the alarm pulsed until Stop(fx)
            Assert.That(run.Tasks.All(t => !t.IsRunning), Is.True);
            Assert.That(ticks, Is.LessThan(100_000));
        }

        [Test]
        public void AOneLineForkTakesItsWaitsProgress()
        {
            Level lv = new();
            Execution run = lv.Start("task t = fork wait Seconds(2)\nwait all t\nLog(\"done\")");
            run.Tick(0);
            ForkTask task = run.Tasks.Single();
            Assert.That(task.UsesProgress, Is.True);
            run.Tick(1);
            Assert.That(task.Progress, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(lv.log, Is.Empty);
            run.Tick(1);
            Assert.That(lv.log, Is.EqualTo(new[] { "done" }));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void StopForkEndsTheTaskFromInsideItsLoops()
        {
            Level lv = new();
            Execution run = lv.Start("int n = 0\ntask t = fork loop\n\twhile (true)\n\t\tn++\n\t\tif (n == 3)\n\t\t\tstop fork\n\t\twait Frame()\nwait all t\nLog(\"n \" + n)");
            lv.RunAll(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "n 3" }));
            Assert.That(run.Tasks.Single().IsFinished, Is.True);
        }

        [Test]
        public void ForkWhileAndForkForRunTheWholeLoop()
        {
            Level lv = new();
            Execution run = lv.Start("int n = 0\ntask t = fork while (n < 3)\n\tn++\n\twait Frame()\nwait t\nLog(\"n \" + n)");
            lv.RunAll(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "n 3" }), run.Error?.ToString());

            lv = new();
            run = lv.Start("int sum = 0\ntask t = fork for (int i = 1; i <= 3; i++)\n\tsum += i\n\twait Frame()\nwait t\nLog(\"sum \" + sum)");
            lv.RunAll(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "sum 6" }), run.Error?.ToString());
        }

        [Test]
        public void WaitUntilAllAndAny()
        {
            Level lv = new();
            Execution run = lv.Start("bool a = false\nbool b = false\ntask t = fork\n\twait until any a, b\n\tLog(\"any\")\n\twait until all a, b\n\tLog(\"all\")\nwait Frame()\na = true\nwait Frame()\nb = true\nwait t");
            lv.RunAll(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "any", "all" }), run.Error?.ToString());
        }

        [Test]
        public void BreakInAForkEndsOnlyItsLoop()
        {
            Level lv = new();
            Execution run = lv.Start("int n = 0\ntask t = fork\n\tloop\n\t\tn++\n\t\tif (n == 3) break\n\t\twait Frame()\n\tLog(\"after loop \" + n)\nwait all t\nLog(\"done\")");
            lv.RunAll(run);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished), run.Error?.ToString());
            Assert.That(lv.log, Is.EqualTo(new[] { "after loop 3", "done" }));
        }

        [Test]
        public void StoppingItsOwnTaskIsStopFork()
        {
            Level lv = new();
            Execution run = lv.Start("int n = 0\ntask t = fork loop\n\tn++\n\tif (n == 2)\n\t\tstop t\n\twait Frame()\nwait all t\nstop t\nLog(\"n \" + n)");
            lv.RunAll(run);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished), run.Error?.ToString());
            Assert.That(lv.log, Is.EqualTo(new[] { "n 2" }));

            // A task variable of a loop body: the fork block's copy holds its own task.
            lv = new();
            run = lv.Start("for (int i = 0; i < 2; i++)\n\ttask t = fork loop\n\t\twait Frame()\n\t\tstop t\n\twait all t\nLog(\"ok\")");
            lv.RunAll(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "ok" }), run.Error?.ToString());
        }

        [Test]
        public void StoppingATaskStopsTheForksItStarted()
        {
            Level lv = new();
            Execution run = lv.Start("int n = 0\ntask outer = fork\n\tfork loop\n\t\tn++\n\t\twait Frame()\n\twait Seconds(100)\nwait Frame()\nstop outer\nwait Frame()\nwait Frame()\nLog(\"n \" + n)");
            lv.RunAll(run);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished), run.Error?.ToString());
            Assert.That(run.Tasks.All(t => t.IsFinished), Is.True);
            Assert.That(lv.log, Is.EqualTo(new[] { "n 1" }));
        }

        [Test]
        public void LoopRunsUntilStopped()
        {
            Level lv = new();
            Execution run = lv.Start("int n = 0\ntask fx = fork loop\n\tn++\n\twait Frame()\nwait Frame()\nwait Frame()\nstop fx\nLog(\"n \" + n)");
            lv.RunAll(run);
            Assert.That(lv.log, Is.EqualTo(new[] { "n 2" }));
        }

        [Test]
        public void RefCollectionsComeFromTheRefs()
        {
            Level lv = new();
            Execution run = lv.Start("link list<ILight> lamps\nlink map<string, ILight> named\nfor (ILight l in lamps)\n\tFlash(l, 1)\nFlash(named[\"b\"], 2)\nLog(\"\" + lamps.Count)");
            run.refs["lamps"] = new List<object> { "x", "y" };
            run.refs["named"] = new Dictionary<string, object> { { "b", "z" } };
            lv.RunAll(run);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished), run.Error?.ToString());
            Assert.That(lv.log, Is.EqualTo(new[] { "flash 1 @0", "flash 1 @0", "flash 2 @0", "2" }));
        }

        [Test]
        public void TheWaveScriptInHardMode()
        {
            Level lv = new();
            Execution run = lv.Start(DocExampleTests.WaveScript, null, null, 4, true);
            lv.RunAll(run, 0.1f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished), run.Error?.ToString());
            // 10 + wave * 8 per side for waves 1..4, a blocking brute on wave 2, two brutes racing on wave 4.
            int expected = 2 * (18 + 26 + 34 + 42) + 1 + 2;
            Assert.That(run.GetOutputs()[1], Is.EqualTo(expected));
        }
    }
}
