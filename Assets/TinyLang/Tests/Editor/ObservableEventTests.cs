using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tiny.Runtime;
using static Tiny.Compiler.Tests.TestUtil;

namespace Tiny.Compiler.Tests
{
    public class ObservableLang : TinyLang
    {
        protected override void Define(TinyLangBuilder b)
        {
            b.AddClass<Flag>();
            b.AddValue((Flag f) => f.Value, (Flag f, bool v) => f.Value = v);
            b.AddClass<Counter>();
            b.AddValue((Counter c) => c.Value, (Counter c, int v) => c.Value = v);
            b.AddMethod("Clear", (Counter c) => { c.Value = 0; });
            b.AddClass<Door>();
            b.AddProperty("IsOpen", (Door d) => d.open);
        }
    }

    public interface IBool : IChanging
    {
        bool Value { get; set; }
    }

    public sealed class BoolState : IBool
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

    public interface IEvent
    {
        event Action Raised;
        void Raise();
    }

    public sealed class Bell : IEvent
    {
        public event Action Raised;
        public void Raise() => Raised?.Invoke();
    }

    /// <summary>The shared state names the samples use: IBool, IEvent and wait Raised(e).</summary>
    public class StateLang : TinyLang
    {
        protected override void Define(TinyLangBuilder b)
        {
            b.AddInterface<IBool>();
            b.AddValue((IBool s) => s.Value, (IBool s, bool v) => s.Value = v);
            b.AddInterface<IEvent>();
            b.AddWait("Raised", (IEvent e, Action resume) =>
            {
                void Once()
                {
                    e.Raised -= Once;
                    resume();
                }
                e.Raised += Once;
            });
        }
    }

    /// <summary>TinyObservable: a value computed from its links, kept up to date while observed.</summary>
    public class ObservableTests
    {
        static TinyObservable<ObservableLang, bool> Either(Flag a, Flag b)
        {
            TinyObservable<ObservableLang, bool> o = new("link Flag a\nlink Flag b\nout bool open = a | b");
            o.Refs["a"] = a;
            o.Refs["b"] = b;
            return o;
        }

        static CompileResult Compile(string code)
        {
            TinyObservable<ObservableLang, bool> o = new(code);
            o.GetCompiled();
            return o.LastCompileResult;
        }

        [Test]
        public void ValueRunsWhenNotObserved()
        {
            Flag a = new(), b = new();
            TinyObservable<ObservableLang, bool> o = Either(a, b);
            Assert.That(o.Value, Is.False);
            b.Value = true;
            Assert.That(o.Value, Is.True);
        }

        [Test]
        public void TheFirstListenerRefreshesTheValueWithoutRaising()
        {
            Flag a = new(), b = new();
            TinyObservable<ObservableLang, bool> o = Either(a, b);
            Assert.That(o.Value, Is.False);
            a.Value = true;
            int raised = 0;
            o.OnChanged += () => raised++;
            Assert.That(raised, Is.EqualTo(0));
            Assert.That(o.Value, Is.True);
        }

        [Test]
        public void ALinkChangeRunsItAgainAndRaisesOnlyWhenTheValueChanged()
        {
            Flag a = new(), b = new();
            TinyObservable<ObservableLang, bool> o = Either(a, b);
            List<bool> seen = new();
            o.OnChanged += () => seen.Add(o.Value);
            a.Value = true;
            b.Value = true; // still open: runs, raises nothing
            a.Value = false;
            b.Value = false;
            Assert.That(seen, Is.EqualTo(new[] { true, false }));
            Assert.That(o.Execution.RunId, Is.EqualTo(5));
        }

        [Test]
        public void ListenerCountFollowsOnChanged()
        {
            TinyObservable<ObservableLang, bool> o = Either(new Flag(), new Flag());
            Action listener = () => { };
            o.OnChanged += listener;
            o.OnChanged += () => { };
            Assert.That(o.ListenerCount, Is.EqualTo(2));
            o.OnChanged -= listener;
            Assert.That(o.ListenerCount, Is.EqualTo(1));
        }

        [Test]
        public void WithoutListenersItDoesNotListen()
        {
            Flag a = new(), b = new();
            TinyObservable<ObservableLang, bool> o = Either(a, b);
            Action handler = () => { };
            o.OnChanged += handler;
            o.OnChanged -= handler;
            int runs = o.Execution.RunId;
            a.Value = true;
            Assert.That(o.Execution.RunId, Is.EqualTo(runs));
            Assert.That(o.Value, Is.True);
        }

        [Test]
        public void ATupleRaisesWhenAnyPartChanged()
        {
            Counter c = new();
            TinyObservable<ObservableLang, (int n, bool big)> o = new("link Counter c\nout int n = c\nout bool big = c > 5");
            o.Refs["c"] = c;
            int raised = 0;
            o.OnChanged += () => raised++;
            c.Value = 3;
            c.Value = 9;
            Assert.That(raised, Is.EqualTo(2));
            Assert.That(o.Value, Is.EqualTo((9, true)));
        }

        [Test]
        public void RecomputeRunsAndRaisesForLinksThatCannotTell()
        {
            Door door = new();
            TinyObservable<ObservableLang, bool> o = new("link Door door\nout bool open = door.IsOpen");
            o.Refs["door"] = door;
            int raised = 0;
            o.OnChanged += () => raised++;
            door.open = true;
            Assert.That(o.Value, Is.False);
            Assert.That(o.Recompute(), Is.True);
            Assert.That(raised, Is.EqualTo(1));
        }

        [Test]
        public void AFailedRunAfterAChangeGoesToFailedAndKeepsTheValue()
        {
            Counter c = new();
            TinyObservable<ObservableLang, int> o = new("link Counter c\nout int r = 10 / (c - 3)");
            o.Refs["c"] = c;
            string failed = null;
            o.Failed += m => failed = m;
            o.OnChanged += () => { };
            Assert.That(o.Value, Is.EqualTo(-3));
            c.Value = 3;
            Assert.That(failed, Does.Contain("Line 2"));
            Assert.That(o.Value, Is.EqualTo(-3));
        }

        [TestCase("link Counter c\nout bool open = false\nwait Seconds(1)", "'wait' is not allowed in a TinyObservable")]
        [TestCase("link Counter c\nout bool open = false\nfork\n\topen = true", "'fork' is not allowed in a TinyObservable")]
        [TestCase("link Counter c\nout bool open = false\nc = 3", "only reads its links: it can't change 'c'")]
        [TestCase("link Counter c\nout bool open = false\nc.Clear()", "only reads its links: it can't change 'c'")]
        [TestCase("link Counter c\nout bool open = false\ninvoke", "'invoke' is only allowed in a TinyEvent")]
        [TestCase("in int x\nout bool open = false", "Extra signature variable")]
        public void CompileErrors(string code, string error) => AssertError(Compile(code), error);

        [Test]
        public void ALocalCopyOfALinkStillCompiles() => AssertOk(Compile("link Counter c\nout bool open = c > 2\nint n = c\nn = 4"));
    }

    /// <summary>TinyEvent: a main loop that runs while broadcasting and invokes its outputs.</summary>
    public class EventTests
    {
        static CompileResult Compile(string code)
        {
            TinyEvent<ObservableLang> e = new(code);
            e.GetCompiled();
            return e.LastCompileResult;
        }

        static TinyEvent<ObservableLang, int> Hits(Counter c)
        {
            TinyEvent<ObservableLang, int> e = new("link Counter c\nout int n\nwait until change c\nn = c\ninvoke");
            e.Refs["c"] = c;
            return e;
        }

        [Test]
        public void NothingRunsUntilStartBroadcastThenItLoops()
        {
            Counter c = new();
            TinyEvent<ObservableLang, int> e = Hits(c);
            List<int> seen = new();
            e.Invoked += seen.Add;
            Assert.That(e.Status, Is.EqualTo(ExecutionStatus.NotStarted));
            e.StartBroadcast();
            Assert.That(e.IsRunning && e.IsBroadcasting, Is.True);
            c.Value = 1;
            c.Value = 2;
            c.Value = 5;
            Assert.That(seen, Is.EqualTo(new[] { 1, 2, 5 }));
            Assert.That(e.IsRunning, Is.True);
        }

        [Test]
        public void ListenersNeitherStartNorStopIt()
        {
            Counter c = new();
            TinyEvent<ObservableLang, int> e = Hits(c);
            Action<int> handler = _ => { };
            e.Invoked += handler;
            Assert.That(e.Status, Is.EqualTo(ExecutionStatus.NotStarted));
            e.StartBroadcast();
            e.Invoked -= handler;
            c.Value = 1;
            c.Value = 2;
            Assert.That(e.IsRunning, Is.True);
            Assert.That(e.Execution.Round, Is.EqualTo(2));
        }

        [Test]
        public void StopBroadcastLetsThePassFinish()
        {
            Counter c = new();
            TinyEvent<ObservableLang, int> e = Hits(c);
            List<int> seen = new();
            e.Invoked += seen.Add;
            e.StartBroadcast();
            e.StopBroadcast();
            Assert.That(e.IsRunning, Is.True);
            Assert.That(e.IsBroadcasting, Is.False);
            c.Value = 1;
            Assert.That(seen, Is.EqualTo(new[] { 1 }));
            Assert.That(e.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void StartBroadcastDuringTheLastPassKeepsItGoing()
        {
            Counter c = new();
            TinyEvent<ObservableLang, int> e = Hits(c);
            e.StartBroadcast();
            e.StopBroadcast();
            int runId = e.Execution.RunId;
            e.StartBroadcast();
            c.Value = 1;
            c.Value = 2;
            Assert.That(e.IsRunning, Is.True);
            Assert.That(e.Execution.Round, Is.EqualTo(2));
            Assert.That(e.Execution.RunId - e.Execution.Round, Is.EqualTo(runId));
        }

        [Test]
        public void ADebugBroadcastPausesAtBreakpointsAndKeepsBroadcasting()
        {
            Counter c = new();
            TinyEvent<ObservableLang, int> e = Hits(c);
            e.Breakpoints.Add(4);
            List<int> seen = new();
            e.Invoked += seen.Add;
            e.StartBroadcast(true);
            c.Value = 1;
            Assert.That(e.Execution.IsPaused && e.IsBroadcasting, Is.True);
            e.Execution.Resume();
            e.Execution.Advance();
            Assert.That(seen, Is.EqualTo(new[] { 1 }));
            Assert.That(e.Execution.Round, Is.EqualTo(1));
        }

        [Test]
        public void StopEndsItAtOnce()
        {
            Counter c = new();
            TinyEvent<ObservableLang, int> e = Hits(c);
            List<int> seen = new();
            e.Invoked += seen.Add;
            e.StartBroadcast();
            e.Stop();
            c.Value = 1;
            Assert.That(e.Status, Is.EqualTo(ExecutionStatus.Stopped));
            Assert.That(e.IsBroadcasting, Is.False);
            Assert.That(seen, Is.Empty);
        }

        [Test]
        public void WaitUntilSubscribersIsTickFree()
        {
            TinyEvent<ObservableLang, int> e = new("out int n\nwait until subscribers > 0\nn = subscribers\ninvoke\nwait Seconds(1)");
            e.StartBroadcast();
            List<int> seen = new();
            e.Invoked += seen.Add;
            Assert.That(seen, Is.EqualTo(new[] { 1 }));
        }

        [Test]
        public void SubscribersCountsTheListenersAtTheStart()
        {
            TinyEvent<ObservableLang, int> e = new("out int n = subscribers\ninvoke\nwait Seconds(1)");
            List<int> seen = new();
            e.Invoked += seen.Add;
            e.Invoked += _ => { };
            e.StartBroadcast();
            Assert.That(seen, Is.EqualTo(new[] { 2 }));
        }

        [Test]
        public void SubscribersIsReadOnly() =>
            AssertError(Compile("subscribers = 1\nwait Seconds(1)"), "can't change it");

        [Test]
        public void SubscribersIsOnlyInAnEvent()
        {
            TinyCoroutine<ObservableLang, ValueTuple, ValueTuple> c = new("int n = subscribers");
            c.GetCompiled();
            AssertError(c.LastCompileResult, "subscribers");
        }

        [Test]
        public void ListenerCountCountsBothKindsOfListeners()
        {
            TinyEvent<ObservableLang> e = new("wait Seconds(1)\ninvoke");
            Assert.That(e.ListenerCount, Is.EqualTo(0));
            Action ping = () => { };
            e.Invoked += ping;
            ((TinyEvent<ObservableLang, ValueTuple>)e).Invoked += _ => { };
            Assert.That(e.ListenerCount, Is.EqualTo(2));
            e.Invoked -= ping;
            Assert.That(e.ListenerCount, Is.EqualTo(1));
        }

        [Test]
        public void WithoutOutputsListenersTakeNoParameter()
        {
            Flag f = new();
            TinyEvent<ObservableLang> e = new("link Flag f\nwait until f\ninvoke\nwait until !f");
            e.Refs["f"] = f;
            int pings = 0;
            e.Invoked += () => pings++;
            e.StartBroadcast();
            f.Value = true;
            f.Value = false;
            f.Value = true;
            Assert.That(pings, Is.EqualTo(2));
        }

        [Test]
        public void AForkCanInvoke()
        {
            Counter a = new(), b = new();
            TinyEvent<ObservableLang, string> e = new("link Counter a\nlink Counter b\nout string who = \"\"\ntask ta = fork\n\twait until change a\n\twho = \"a\"\n\tinvoke\nwait until change b\nwho = \"b\"\ninvoke\nwait all ta");
            e.Refs["a"] = a;
            e.Refs["b"] = b;
            List<string> seen = new();
            e.Invoked += seen.Add;
            e.StartBroadcast();
            b.Value = 1;
            a.Value = 1;
            b.Value = 2;
            Assert.That(seen, Is.EqualTo(new[] { "b", "a", "b" }));
        }

        [Test]
        public void ChangeAnyTakesSeveralObjects()
        {
            Counter a = new(), b = new();
            TinyEvent<ObservableLang> e = new("link Counter a\nlink Counter b\nwait until change any a, b\ninvoke");
            e.Refs["a"] = a;
            e.Refs["b"] = b;
            int pings = 0;
            e.Invoked += () => pings++;
            e.StartBroadcast();
            a.Value = 1;
            b.Value = 1;
            Assert.That(pings, Is.EqualTo(2));
        }

        [Test]
        public void ChangeAllWaitsForEachObject()
        {
            Counter a = new(), b = new();
            TinyEvent<ObservableLang> e = new("link Counter a\nlink Counter b\nwait until change all a, b\ninvoke");
            e.Refs["a"] = a;
            e.Refs["b"] = b;
            int pings = 0;
            e.Invoked += () => pings++;
            e.StartBroadcast();
            a.Value = 1;
            a.Value = 2;
            Assert.That(pings, Is.EqualTo(0));
            b.Value = 1;
            Assert.That(pings, Is.EqualTo(1));
        }

        [Test]
        public void TickingWaitsAreTicked()
        {
            TinyEvent<ObservableLang> e = new("wait Seconds(1)\ninvoke");
            int pings = 0;
            e.Invoked += () => pings++;
            e.StartBroadcast();
            for (int i = 0; i < 3; i++) e.Tick(1);
            Assert.That(pings, Is.EqualTo(3));
        }

        [Test]
        public void AWaitThatIsOverAtOnceYieldsInsteadOfFreezing()
        {
            TinyEvent<ObservableLang> e = new("wait Seconds(0)\ninvoke");
            int pings = 0;
            e.Invoked += () => pings++;
            e.StartBroadcast();
            Assert.That(pings, Is.GreaterThan(0));
            Assert.That(e.IsRunning, Is.True);
        }

        [Test]
        public void AForkLoopMakesAPassThatNeverEnds()
        {
            TinyEvent<ObservableLang> e = new("task t = fork loop\n\twait Seconds(1)\n\tinvoke\nwait t");
            int pings = 0;
            e.Invoked += () => pings++;
            e.StartBroadcast();
            e.StopBroadcast();
            for (int i = 0; i < 5; i++) e.Tick(1);
            Assert.That(e.IsRunning, Is.True);
            Assert.That(pings, Is.EqualTo(5));
        }

        [TestCase("invoke")]
        [TestCase("link Flag f\nif (f)\n\twait until !f\ninvoke")]
        [TestCase("link Flag f\nwhile (f)\n\twait until !f\ninvoke")]
        [TestCase("link Flag f\nloop\n\tif (f) break\n\twait until f")]
        [TestCase("link Flag f\ntask t = fork\n\twait until f\ninvoke")]
        public void APathToTheEndWithoutAWaitIsAnError(string code) => AssertError(Compile(code), "every way through it must wait");

        [Test]
        public void AReturnWithoutAWaitIsAnError() =>
            AssertError(Compile("link Flag f\nif (f) return\nwait until f"), "every way to a 'return' must wait", 2);

        [TestCase("link Flag f\nif (f)\n\twait until !f\nelse\n\twait until f\ninvoke")]
        [TestCase("link Flag f\nloop\n\twait until f\n\tif (f) break\ninvoke")]
        [TestCase("link Flag f\nloop\n\twait until f\n\tinvoke")]
        [TestCase("link Flag f\ntask t = fork wait until f\ninvoke\nwait all t")]
        [TestCase("link Flag f\ntask t = fork loop\n\twait until change f\nwait until f\nstop t")]
        [TestCase("link Flag f\nwait until f\nif (f) return\ninvoke")]
        public void EveryPathWaits(string code) => AssertOk(Compile(code));

        [TestCase("link Flag f\nfork wait until f\nwait until f", "needs a task variable")]
        [TestCase("link Flag f\ntask t = fork wait until f\nwait until f", "wait for 't'")]
        [TestCase("link Flag f\ntask t = fork wait until f\nif (f)\n\twait all t\nwait until f", "wait for 't'")]
        [TestCase("link Flag f\ntask t = fork wait until f\nwait until f\nif (f) return\nwait all t", "'return' would end")]
        [TestCase("link Flag f\ntask t = fork\n\tfork wait until f\n\twait until f\nwait all t", "needs a task variable")]
        public void ForksMustBeWaitedFor(string code, string error) => AssertError(Compile(code), error);

        [Test]
        public void InvokeIsOnlyForAnEvent()
        {
            TinyCoroutine<ObservableLang, ValueTuple, ValueTuple> c = new("invoke");
            c.GetCompiled();
            AssertError(c.LastCompileResult, "'invoke' is only allowed in a TinyEvent");
        }

        const string LeversAndBell = "link IBool leverA\nlink IBool leverB\nlink IEvent event\n\ntask levers = fork loop \n\twait until change any leverA, leverB\n\tif(leverA & leverB)\n\t\tinvoke\n\ntask bell = fork loop \n\twait Raised(event) \n\tinvoke\n\nwait all levers, bell";

        [Test]
        public void LinksAreVisibleInForksAfterTheMainCodeWaits()
        {
            BoolState a = new(), b = new();
            Bell bell = new();
            TinyEvent<StateLang> e = new(LeversAndBell);
            e.Refs["leverA"] = a;
            e.Refs["leverB"] = b;
            e.Refs["event"] = bell;
            int pings = 0;
            e.Invoked += () => pings++;
            e.StartBroadcast();
            Assert.That(e.LastCompileResult.Diagnostics.Count, Is.EqualTo(0), Dump(e.LastCompileResult));
            a.Value = true;
            b.Value = true;
            bell.Raise();
            Assert.That(e.RuntimeProblem(), Is.Null);
            Assert.That(pings, Is.EqualTo(2));
            Assert.That(e.Execution.Round, Is.EqualTo(0));
        }

        [Test]
        public void APassEndsWhenItsForksHave()
        {
            Counter c = new();
            TinyEvent<ObservableLang> e = new("link Counter c\ntask t = fork\n\twait until change c\n\tinvoke\nwait all t");
            e.Refs["c"] = c;
            int pings = 0;
            e.Invoked += () => pings++;
            e.StartBroadcast();
            Assert.That(e.Execution.Round, Is.EqualTo(0));
            c.Value = 1;
            Assert.That(pings, Is.EqualTo(1));
            Assert.That(e.Execution.Round, Is.EqualTo(1));
        }

        [Test]
        public void ACoroutineForkSeesTheMainCodesVariablesAfterItEnded()
        {
            Flag f = new();
            TinyCoroutine<ObservableLang, ValueTuple, int> c = new("link Flag f\nout int result = 0\nint k = 5\nfork\n\twait until change f\n\tresult = k");
            c.Refs["f"] = f;
            c.Run(default);
            f.Value = true;
            Assert.That(c.Result, Is.EqualTo(5));
        }
}
}
