using System.Linq;
using NUnit.Framework;
using Tiny.Runtime;
using static Tiny.Compiler.Tests.RunUtil;

namespace Tiny.Compiler.Tests
{
    /// <summary>
    /// One script instance keeps its variable values from run to run: only a "= value" in the code, or
    /// Reset, resets one. A pointer set by hand, or a paused run, is played on from (Resume).
    /// </summary>
    public class PersistenceTests
    {
        static LanguageSchema Lang() => new CombatRuntime().lang;

        static int RunOnce(Execution run, params object[] inputs)
        {
            run.Start(inputs);
            run.RunToEnd();
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Finished), run.Error?.ToString());
            return (int)run.GetOutputs()[0];
        }

        [Test]
        public void VariablesKeepTheirValuesFromRunToRun()
        {
            var run = new Execution(CompileOk("[Out] int o = 0\nint n\nn += 1\no = n", Lang()));
            Assert.That(RunOnce(run), Is.EqualTo(1));
            Assert.That(RunOnce(run), Is.EqualTo(2));
            Assert.That(RunOnce(run), Is.EqualTo(3));
            run.Reset();
            Assert.That(RunOnce(run), Is.EqualTo(1));
        }

        [Test]
        public void ACompoundDeclarationWorksOnTheKeptValue()
        {
            var run = new Execution(CompileOk("[In] int g = 0\n[Out] int r = 0\nint o += g\nr = o", Lang()));
            Assert.That(RunOnce(run, 2), Is.EqualTo(2));
            Assert.That(RunOnce(run, 3), Is.EqualTo(5));
            run.Reset();
            Assert.That(RunOnce(run, 4), Is.EqualTo(4));
        }

        [Test]
        public void AnInitializerCanUseTheVariableItself()
        {
            var run = new Execution(CompileOk("[Out] int r = 0\nint n = n + 1\nr = n", Lang()));
            Assert.That(RunOnce(run), Is.EqualTo(1));
            Assert.That(RunOnce(run), Is.EqualTo(2));
            run.Reset();
            Assert.That(RunOnce(run), Is.EqualTo(1));
        }

        [Test]
        public void ACompoundDeclarationInALoopAccumulates()
        {
            var run = new Execution(CompileOk("[Out] int r = 0\nfor (int i = 0; i < 3; i++)\n\tint s += 2\n\tr = s", Lang()));
            Assert.That(RunOnce(run), Is.EqualTo(6));
        }

        [Test]
        public void AnInitializerResetsTheVariableOnEveryRun()
        {
            var run = new Execution(CompileOk("[Out] int o = 0\nint n = 0\nn += 1\no = n", Lang()));
            Assert.That(RunOnce(run), Is.EqualTo(1));
            Assert.That(RunOnce(run), Is.EqualTo(1));
        }

        [Test]
        public void InputsAreOverwrittenWhenTheRunStarts()
        {
            CompiledScript script = CompileOk("[In] int a = 0\n[Out] int o = 0\no = a", Lang());
            var run = new Execution(script);
            Assert.That(RunOnce(run, 4), Is.EqualTo(4));
            run.Start(new object[] { 9 });
            // Before the row's line runs, the variable already holds the caller's value.
            Assert.That(run.TryGetSlot(script.inputs[0], out object a) ? a : null, Is.EqualTo(9));
        }

        [Test]
        public void ValuesCanBeSetBeforeAnyRun()
        {
            CompiledScript script = CompileOk("[Out] int o = 0\nint n\no = n", Lang());
            var run = new Execution(script);
            run.SetValue(script.variables.First(v => v.Name == "n"), 7);
            Assert.That(RunOnce(run), Is.EqualTo(7));
        }

        [Test]
        public void StopEndsTheRunButKeepsTheValues()
        {
            CompiledScript script = CompileOk("int n = 4\nwait Seconds(10)", Lang(), ScriptKind.Coroutine);
            var run = new Execution(script);
            run.Start();
            run.Tick(0);
            run.Stop();
            Assert.That(run.CurrentStatement, Is.Null);
            Assert.That(run.TryGetSlot(script.variables.First(v => v.Name == "n"), out object n) ? n : null, Is.EqualTo(4));
        }

        [Test]
        public void APointerSetWithoutARunStartsOnePausedThere()
        {
            CompiledScript script = CompileOk("[Out] int o = 0\no = 1\no = o + 10", Lang());
            var run = new Execution(script);
            Statement third = run.StatementAtLine(3);
            Assert.That(run.MovePointer(third), Is.True);
            Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Running));
            Assert.That(run.IsPaused, Is.True);
            Assert.That(run.CurrentStatement, Is.SameAs(third));

            run.SetValue(script.outputs[0], 5);
            Assert.That(run.Resume(), Is.True); // plays on from the pointer: line 2 is skipped
            run.RunToEnd();
            Assert.That(run.GetOutputs()[0], Is.EqualTo(15));
            Assert.That(run.CurrentStatement, Is.Null); // finished: the next Play starts from the top

            Assert.That(run.Resume(), Is.False);
            run.RunToEnd();
            Assert.That(run.GetOutputs()[0], Is.EqualTo(11));
        }

        [Test]
        public void ResumeTakesTheNewInputs()
        {
            CompiledScript script = CompileOk("[In] int a = 0\n[Out] int o = 0\no = a", Lang());
            var run = new Execution(script);
            run.StartDebug(new object[] { 1 });
            run.Step(); // [In] int a
            run.Pause();
            run.Resume(new object[] { 6 });
            run.RunToEnd();
            Assert.That(run.GetOutputs()[0], Is.EqualTo(6));
        }
    }
}
