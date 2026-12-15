using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tiny.Runtime;

namespace Tiny.Compiler.Tests
{
    /// <summary>A host state that tells when it changes, like the shared states.</summary>
    public sealed class Flag : IChanging
    {
        bool _value;
        public event Action OnChanged;

        public bool Value
        {
            get => _value;
            set
            {
                if (_value == value) return;
                _value = value;
                OnChanged?.Invoke();
            }
        }
    }

    /// <summary>A host number state that tells when it changes.</summary>
    public sealed class Counter : IChanging
    {
        int _value;
        public event Action OnChanged;

        public int Value
        {
            get => _value;
            set
            {
                _value = value;
                OnChanged?.Invoke();
            }
        }
    }

    /// <summary>A read-only state: scripts read its level but can't set it.</summary>
    public sealed class Gauge
    {
        public float level;
    }

    /// <summary>A host object that doesn't tell when it changes: waiting on it needs ticks.</summary>
    public sealed class Door
    {
        public bool open;
    }

    public class EventWaitLang : TinyLang
    {
        /// <summary>The resume callback of the last 'wait Signal()'.</summary>
        public Action signal;

        protected override void Define(TinyLangBuilder b)
        {
            b.AddClass<Flag>();
            b.AddValue((Flag f) => f.Value, (Flag f, bool v) => f.Value = v);
            b.AddClass<Counter>();
            b.AddValue((Counter c) => c.Value, (Counter c, int v) => c.Value = v);
            b.AddClass<Gauge>();
            b.AddValue((Gauge g) => g.level);
            b.AddClass<Door>();
            b.AddProperty("IsOpen", (Door d) => d.open);
            b.AddWait("Signal", (Action resume) => signal = resume);
        }
    }

    /// <summary>Waits that resume their script at once, inside the call that ended them, without ticks.</summary>
    public class EventWaitTests
    {
        static TinyCoroutine<EventWaitLang, Flag, int> Run(string code, Flag flag)
        {
            TinyCoroutine<EventWaitLang, Flag, int> c = new("in Flag flag\nout int result = 0\n" + code);
            c.Run(flag);
            return c;
        }

        [Test]
        public void UntilChangeResumesInsideOnChanged()
        {
            Flag flag = new();
            TinyCoroutine<EventWaitLang, Flag, int> c = Run("wait until change flag\nresult = 1", flag);
            Assert.That(c.Execution.Ticker.Count, Is.EqualTo(0));
            flag.Value = true;
            Assert.That(c.IsDone, Is.True);
            Assert.That(c.Result, Is.EqualTo(1));
        }

        [Test]
        public void WaitUntilAStateConvertsItAndNeedsNoTicks()
        {
            Flag flag = new();
            TinyCoroutine<EventWaitLang, Flag, int> c = Run("task reach = fork wait until flag\nwait all reach\nresult = 2", flag);
            Assert.That(c.Execution.Ticker.Count, Is.EqualTo(0));
            Assert.That(c.IsRunning, Is.True);
            flag.Value = true;
            Assert.That(c.Result, Is.EqualTo(2));
        }

        [Test]
        public void WaitUntilChecksAgainOnlyWhenAPartChanges()
        {
            Flag flag = new();
            TinyCoroutine<EventWaitLang, Flag, int> c = Run("int n = 0\ntask t = fork\n\twait until flag.Value & n == 2\n\tresult = n\nn = 2\nwait all t", flag);
            Assert.That(c.IsRunning, Is.True);
            flag.Value = true;
            Assert.That(c.Result, Is.EqualTo(2));
        }

        [Test]
        public void AStateConvertsInsideOperatorsAndTheWaitStaysEventDriven()
        {
            Counter turned = new();
            TinyCoroutine<EventWaitLang, Counter, string> c = new("in Counter turned\nout string result = \"\"\nwait until turned >= 360\nfloat half = -turned / 2.0\nresult = alloc \"turned \" + turned + \" \" + half + \" \" + (turned == 400)");
            c.Run(turned);
            Assert.That(c.Execution.Ticker.Count, Is.EqualTo(0));
            turned.Value = 200;
            Assert.That(c.IsRunning, Is.True);
            turned.Value = 400;
            Assert.That(c.Result, Is.EqualTo("turned 400 -200 true"));
        }

        [Test]
        public void AssigningAValueToAStateSetsIt()
        {
            Counter turned = new();
            TinyCoroutine<EventWaitLang, Counter, int> c = new("in Counter turned\nout int result = 0\nturned = 10\nturned += 5\nturned++\nCounter local = turned\nlocal = 20\nresult = turned");
            c.Run(turned);
            Assert.That(turned.Value, Is.EqualTo(20));
            Assert.That(c.Result, Is.EqualTo(20));
        }

        [Test]
        public void AssigningAnotherStateToALocalRebindsIt()
        {
            Counter a = new(), b = new();
            TinyCoroutine<EventWaitLang, Counter, Counter> c = new("in Counter a\nout Counter result\nresult = a\nresult = 3");
            c.Run(a);
            Assert.That(c.Result, Is.SameAs(a));
            Assert.That(a.Value, Is.EqualTo(3));
            Assert.That(b.Value, Is.EqualTo(0));
        }

        [Test]
        public void SettingALoopVariablesStateCountsAsUsingIt()
        {
            CompileResult r = TinyCompiler.Compile("in list<Counter> counters\nfor (Counter c in counters)\n\tc = 0", TinyLang.Get<EventWaitLang>().Schema, new() { Kind = ScriptKind.Coroutine });
            Assert.That(r.Diagnostics, Is.Empty);
        }

        [Test]
        public void AStateWithoutASetterCantBeAssigned()
        {
            CompileResult r = TinyCompiler.Compile("link Gauge g\ng = 2", TinyLang.Get<EventWaitLang>().Schema, new() { Kind = ScriptKind.Coroutine });
            TestUtil.AssertSingleError(r, "'g' is a Gauge, and its value can't be set");
        }

        [Test]
        public void SettingAStateWakesItsWaitAtOnce()
        {
            Counter turned = new();
            TinyCoroutine<EventWaitLang, Counter, int> c = new("in Counter turned\nout int result = 0\ntask t = fork\n\twait until turned >= 3\n\tresult = turned\nturned = 3\nwait all t");
            c.Run(turned);
            Assert.That(c.Result, Is.EqualTo(3));
        }

        [Test]
        public void AVariableWrittenByAnotherTaskResumesTheWaitInTheSameRun()
        {
            TinyCoroutine<EventWaitLang, Flag, int> c = Run("int n = 0\ntask t = fork\n\twait until n > 0\n\tresult = n * 10\nn = 3\nwait all t", new());
            Assert.That(c.Result, Is.EqualTo(30));
        }

        [Test]
        public void AnObjectThatDoesntTellIsPolled()
        {
            Door door = new();
            TinyCoroutine<EventWaitLang, Door, int> c = new("in Door door\nout int result = 0\nwait until door.IsOpen\nresult = 1");
            c.Run(door);
            Assert.That(c.Execution.Ticker.Count, Is.EqualTo(1));
            door.open = true;
            Assert.That(c.IsRunning, Is.True);
            c.Tick(0.1f);
            Assert.That(c.Result, Is.EqualTo(1));
        }

        [Test]
        public void AChangeOfAValueThatDoesntTellIsPolled()
        {
            Door door = new();
            TinyCoroutine<EventWaitLang, Door, int> c = new("in Door door\nout int result = 0\nwait until change door.IsOpen\nresult = 1");
            c.Run(door);
            c.Tick(0.1f);
            Assert.That(c.IsRunning, Is.True);
            door.open = true;
            c.Tick(0.1f);
            Assert.That(c.Result, Is.EqualTo(1));
        }

        [Test]
        public void AChangeOfACollectionIsAChangeOfItsItems()
        {
            TinyCoroutine<EventWaitLang, Flag, int> c = Run("list<int> xs = alloc [1]\ntask t = fork wait until change xs\nwait Seconds(1)\nxs[0] = 1\nwait Seconds(1)\nbool unchanged = IsRunning(t)\nxs.Add(2)\nwait t\nresult = unchanged ? 2 : 1", new());
            for (int i = 0; i < 4 && c.IsRunning; i++) c.Tick(1);
            Assert.That(c.Result, Is.EqualTo(2));
        }

        [Test]
        public void AResumeCallbackWaitResumesAtOnceAndALateCallDoesNothing()
        {
            EventWaitLang lang = TinyLang.Get<EventWaitLang>();
            TinyCoroutine<EventWaitLang, Flag, int> c = Run("wait Signal()\nresult += 5", new());
            Assert.That(c.IsRunning, Is.True);
            lang.signal();
            Assert.That(c.Result, Is.EqualTo(5));

            c.Run(new());
            Action late = lang.signal;
            c.Stop();
            late();
            Assert.That(c.Status, Is.EqualTo(ExecutionStatus.Stopped));
        }

        [Test]
        public void StoppingReleasesTheSubscriptions()
        {
            Flag flag = new();
            TinyCoroutine<EventWaitLang, Flag, int> c = Run("wait until flag\nresult = 1", flag);
            c.Stop();
            flag.Value = true;
            Assert.That(c.Status, Is.EqualTo(ExecutionStatus.Stopped));
        }

        [Test]
        public void OnEndGetsTheOutputsOnlyWhenItsOwnRunFinishes()
        {
            Flag flag = new();
            TinyCoroutine<EventWaitLang, Flag, int> c = new("in Flag flag\nout int result = 0\nwait until change flag\nresult = 7");
            List<int> ended = new();
            c.Run(flag, ended.Add);
            c.Stop();
            c.Run(flag, r => ended.Add(r + 1));
            c.Run(flag);
            flag.Value = true;
            Assert.That(c.Result, Is.EqualTo(7));
            Assert.That(ended, Is.Empty);

            c.Run(flag, ended.Add);
            flag.Value = false;
            Assert.That(ended, Is.EqualTo(new[] { 7 }));
        }

        [Test]
        public void AHeldRunResumesWhenReleased()
        {
            Flag flag = new();
            TinyCoroutine<EventWaitLang, Flag, int> c = Run("wait until change flag\nresult = 1", flag);
            ResumeGate gate = ResumeGate.Hold;
            c.Execution.Gate = () => gate;
            flag.Value = true;
            Assert.That(c.IsRunning, Is.True);
            gate = ResumeGate.Go;
            c.Execution.Advance();
            Assert.That(c.Result, Is.EqualTo(1));
        }
    }
}
