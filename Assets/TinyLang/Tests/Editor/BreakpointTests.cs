using System.Collections.Generic;
using NUnit.Framework;
using Tiny.Runtime;
using static Tiny.Compiler.Tests.RunUtil;

namespace Tiny.Compiler.Tests
{
    /// <summary>Breakpoints: only a run started with StartDebug pauses at them.</summary>
    public class BreakpointTests
    {
        const string Loop = "[Out] int sum = 0\nfor (int i = 0; i < 3; i += 1)\n\tsum += i\nsum += 100";

        static Execution Make(string source, ScriptKind kind, params int[] lines)
        {
            var run = new Execution(CompileOk(source, TestUtil.LevelLang(), kind));
            run.Breakpoints = new HashSet<int>(lines);
            return run;
        }

        static int Line(Execution run) => run.CurrentStatement?.Span.Line ?? -1;

        [Test]
        public void NormalRunIgnoresBreakpoints()
        {
            Execution run = Make(Loop, ScriptKind.Method, 3);
            run.Start();
            Assert.That(run.RunToEnd(), Is.EqualTo(ExecutionStatus.Finished));
            Assert.That(run.GetOutputs()[0], Is.EqualTo(103));
        }

        [Test]
        public void DebugMethodStopsAtEachHitAndContinues()
        {
            Execution run = Make(Loop, ScriptKind.Method, 3);
            run.StartDebug();
            for (int i = 0; i < 3; i++)
            {
                Assert.That(run.RunToEnd(), Is.EqualTo(ExecutionStatus.Running));
                Assert.That(run.IsPaused, Is.True);
                Assert.That(run.BreakpointLine, Is.EqualTo(3));
                Assert.That(Line(run), Is.EqualTo(3));
                Assert.That(run.GetOutputs()[0], Is.EqualTo(i * (i - 1) / 2)); // before "sum += i"
            }
            Assert.That(run.RunToEnd(), Is.EqualTo(ExecutionStatus.Finished));
            Assert.That(run.GetOutputs()[0], Is.EqualTo(103));
        }

        [Test]
        public void ForHeaderStopsOncePerIteration()
        {
            Execution run = Make(Loop, ScriptKind.Method, 2);
            run.StartDebug();
            int stops = 0;
            while (run.RunToEnd() == ExecutionStatus.Running && stops < 20) stops++;
            // The initializer, then each step: not again on the condition right after.
            Assert.That(stops, Is.EqualTo(4));
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void DebugCoroutinePausesUntilContinued()
        {
            Execution run = Make("[Out] int n = 0\nn += 1\nwait Frame()\nn += 10", ScriptKind.Coroutine, 4);
            run.StartDebug();
            run.Tick(0);
            run.Tick(0.016f);
            Assert.That(run.IsPaused, Is.True);
            Assert.That(run.BreakpointLine, Is.EqualTo(4));
            run.Tick(0.016f);
            Assert.That(run.GetOutputs()[0], Is.EqualTo(1));
            run.Continue();
            run.Tick(0.016f);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished));
            Assert.That(run.GetOutputs()[0], Is.EqualTo(11));
        }

        [Test]
        public void BreakpointsCanChangeDuringTheRun()
        {
            var lines = new HashSet<int>();
            Execution run = Make("[Out] int n = 0\nn += 1\nwait Frame()\nn += 10", ScriptKind.Coroutine);
            run.Breakpoints = lines;
            run.StartDebug();
            run.Tick(0);
            lines.Add(4);
            run.Tick(0.016f);
            Assert.That(run.BreakpointLine, Is.EqualTo(4));
        }
    }
}
