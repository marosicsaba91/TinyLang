using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tiny.Runtime;
using None = System.ValueTuple;

namespace Tiny.Compiler.Tests
{
    /// <summary>
    /// The language layer without an engine: the plain <see cref="TinyLang"/> as it comes, the
    /// extension API through <see cref="TestLang_Extended"/>, link injection, and the core
    /// <see cref="TinyMethod{TLang,TIn,TOut}"/> / <see cref="TinyCoroutine{TLang,TIn,TOut}"/>.
    /// </summary>
    public class ExtendedLangTests
    {
        static TestLang_Extended Lang => TinyLang.Get<TestLang_Extended>();

        [SetUp]
        public void ClearLog()
        {
            Lang.logged.Clear();
            Lang.clock = 0;
        }

        // ---- Plain TinyLang -----------------------------------------------------------------

        [Test]
        public void PlainTinyLangIsUsable()
        {
            Dictionary<string, object> vars = new()
	            { ["n"] = 4 };
            TinyLang.Run<TinyLang>("in int n = 0\nout string s = \"\"\nout float f = 0\n" +
                                   "s = alloc \"n=\" + n\nf = n > 3 ? n * 1.5 : 0", vars);
            Assert.That(vars["s"], Is.EqualTo("n=4"));
            Assert.That(vars["f"], Is.EqualTo(6f));
        }

        [Test]
        public void PlainTinyLangHasNoFunctions()
        {
            LanguageSchema schema = TinyLang.Get<TinyLang>().Schema;
            foreach (string name in new[] { "Abs", "Clamp", "Min", "Max", "Round", "Select", "Sin", "Log" })
                Assert.That(schema.FindFunctions(name), Is.Empty, name);
            Assert.That(schema.FindGlobal("PI"), Is.Null);
            Assert.That(schema.FindGlobal("time"), Is.Null);
        }

        [Test]
        public void MathBasicsRun()
        {
            Dictionary<string, object> vars = new()
	            { ["n"] = 4 };
            TinyLang.Run<TestLang_Extended>("in int n = 0\nout float f = 0\n" +
                                            "f = Clamp(Abs(-n * 1.5), 0, 5) + Round(0.6, 0) + Remap(n, 0, 8, 0, 1) + Sign(-n)", vars);
            Assert.That(vars["f"], Is.EqualTo(5.5f));
        }

        [Test]
        public void TupleResultsAreTakenApart()
        {
            Dictionary<string, object> vars = new() { ["n"] = 7 };
            TinyLang.Run<TestLang_Extended>("in int n = 0\nout int q = 0\nout float r = 0\nout float m = 0\n" +
                                            "(q, r) = DivMod(n, 3)\nSpan s = (0, 10)\n(s.min, q) = DivMod(q + 7, 4)\nm = s.min", vars);
            Assert.That(vars["q"], Is.EqualTo(1));
            Assert.That(vars["r"], Is.EqualTo(1f));
            Assert.That(vars["m"], Is.EqualTo(2f));
            Assert.That(Lang.Schema.FindFunctions("DivMod")[0].returnType.name, Is.EqualTo("(int, int)"));
        }

        [TestCase("(a, b, c) = DivMod(7, 2)", "gives 2 values")]
        [TestCase("a = DivMod(7, 2)", "take them with (a, b) = DivMod")]
        [TestCase("(a, b) = Abs(1)", "needs a function that gives several values")]
        [TestCase("(a, 1) = DivMod(7, 2)", "Only a variable, a property or an item")]
        public void TupleMisuseIsAnError(string line, string message)
        {
            InvalidOperationException e = Assert.Throws<InvalidOperationException>(() =>
                TinyLang.Run<TestLang_Extended>("out int a = 0\nint b = 0\nint c = 0\n" + line, new()));
            Assert.That(e.Message, Does.Contain(message));
        }

        [Test]
        public void PlainTinyLangHasNoVectors()
        {
            TinyLang lang = TinyLang.Get<TinyLang>();
            Assert.That(lang.Schema.FindType("Vector2"), Is.Null);
            Assert.That(lang.Schema.FindType("Vector3"), Is.Null);
                        Assert.Throws<InvalidOperationException>(() =>
                TinyLang.Run<TinyLang>("out float o = 0\nVector2 v = (1, 2)", new()));
        }

        [Test]
        public void ASubclassKeepsTheStandardLanguage()
        {
            LanguageSchema s = Lang.Schema;
            Assert.That(s.FindFunctions("Max"), Is.Not.Empty);
            Assert.That(s.FindFunctions("Log"), Is.Empty);
            Assert.That(s.FindType("Inventory").kind, Is.EqualTo(TypeKind.Reference));
            Assert.That(s.FindType("Span").kind, Is.EqualTo(TypeKind.Value));
            Assert.That(Lang.FindType(typeof(Inventory)), Is.SameAs(s.FindType("Inventory")));
            Assert.That(Lang.FindType(typeof(double)), Is.Null);
            Assert.That(Lang.DisplayName, Is.EqualTo("Extended test language"));
        }

        // ---- Extensions ---------------------------------------------------------------------

        [Test]
        public void CustomReferenceTypeAndFunctions()
        {
            Inventory inv = new()
	            { gold = 50 };
            Dictionary<string, object> vars = new()
	            { ["inv"] = inv };
            TinyLang.Run<TestLang_Extended>("in Inventory inv\nout bool first = false\nout bool second = false\n" +
                                            "first = inv.Pay(30)\nsecond = inv.Pay(30)\nif (first)\n\tinv.Give(\"sword\")\ninv.gold += 1", vars);
            Assert.That(vars["first"], Is.True);
            Assert.That(vars["second"], Is.False);
            Assert.That(inv.gold, Is.EqualTo(21));
            Assert.That(inv.items, Is.EqualTo(new[] { "sword" }));
            Assert.That(vars["inv"], Is.SameAs(inv));
        }

        [Test]
        public void HostListsAreTheScriptsLists()
        {
            Inventory inv = new();
            inv.items.Add("axe");
            Dictionary<string, object> vars = new()
	            { ["inv"] = inv };
            TinyLang.Run<TestLang_Extended>("in Inventory inv\nout int n = 0\ninv.Items.Add(\"bow\")\nlist<string> all = inv.Items\nn = all.Count", vars);
            Assert.That(inv.items, Is.EqualTo(new[] { "axe", "bow" }));
            Assert.That(vars["n"], Is.EqualTo(2));
            Assert.That(Lang.FindType(typeof(Dictionary<string, List<int>>)).name, Is.EqualTo("map<string, list<int>>"));
        }

        [Test]
        public void CustomValueTypeWithConstructorAndOperator()
        {
            Dictionary<string, object> vars = new()
	            { ["s"] = new Span(1, 5), ["x"] = 6f };
            TinyLang.Run<TestLang_Extended>("in Span s = (0, 0)\nin float x = 0\nout Span moved = (0, 0)\nout bool inside = false\nout float w = 0\n" +
                                            "Span local = (10, 20)\nmoved = s + 2\ninside = moved.Contains(x)\nlocal.min = 15\nmoved.min++\nw = local.width", vars);
            Assert.That(vars["moved"], Is.EqualTo(new Span(4, 7)));
            Assert.That(vars["inside"], Is.True);
            Assert.That(vars["w"], Is.EqualTo(5f));
        }

        [Test]
        public void GlobalIsReadOnEveryUse()
        {
            const string code = "out float o = 0\no = clock * 2";
            Dictionary<string, object> vars = new();
            Lang.clock = 1.5f;
            TinyLang.Run<TestLang_Extended>(code, vars);
            Assert.That(vars["o"], Is.EqualTo(3f));
            Lang.clock = 4;
            TinyLang.Run<TestLang_Extended>(code, vars);
            Assert.That(vars["o"], Is.EqualTo(8f));
        }

        [Test]
        public void ValueTypeTextShowsInStrings()
        {
            Dictionary<string, object> vars = new();
            TinyLang.Run<TestLang_Extended>("out string o = \"\"\nSpan s = (1, 2.5)\no = alloc \"span \" + s", vars);
            Assert.That(vars["o"], Is.EqualTo("span 1..2.5"));
        }

        [Test]
        public void OwnLogIsWhereLogGoes()
        {
            TinyLang.Run<TestLang_Extended>("log \"hello\"\nlog alloc \"hp\" + \" \" + 2.5", new());
            Assert.That(Lang.logged, Is.EqualTo(new[] { "hello", "hp 2.5" }));
        }

        // ---- object parameters ----------------------------------------------------------------

        [Test]
        public void LogTakesAnyValue()
        {
            Dictionary<string, object> vars = new()
	            { ["inv"] = null };
            TinyLang.Run<TestLang_Extended>(
                "in Inventory inv\nlog alloc 3\nlog alloc 0.5\nlog alloc true\nSpan sp = (1, 2)\nlog alloc sp\nlist<int> l = alloc [1, 2, 3]\nlog alloc l\n" +
                "set<string> s = alloc [\"a\"]\nlog alloc \"set\" + \" \" + s\nmap<string, float> m = alloc [\"a\": 1.5]\nlog alloc m\nlog alloc inv\nlog alloc \"n\" + \" \" + (1 + 2)", vars);
            Assert.That(Lang.logged, Is.EqualTo(new[] { "3", "0.5", "true", "1..2", "[1, 2, 3]", "set [\"a\"]", "[\"a\": 1.5]", "none", "n 3" }));
        }

        [Test]
        public void ObjectParameterGetsTheValueAsItIs()
        {
            Dictionary<string, object> vars = new();
            TinyLang.Run<TestLang_Extended>("out string a = \"\"\nout string b = \"\"\nlist<int> l = alloc [1, 2]\nmap<string, int> m = alloc [\"x\": 1]\n" +
                                            "a = Describe(l)\nb = Describe(m)", vars);
            Assert.That(vars["a"], Is.EqualTo("[1, 2]"));
            Assert.That(vars["b"], Is.EqualTo("[\"x\": 1]"));
        }

        [TestCase("string d = Describe((1, 2))", "takes (vector literal)")]
        [TestCase("string d = Describe([1, 2])", "takes (collection literal)")]
        [TestCase("any x = 1", "any")]
        public void ObjectParameterErrors(string code, string error)
        {
            TestUtil.AssertSingleError(TestUtil.Method(code, Lang.Schema), error);
        }

        [Test]
        public void StringPlusAnyValue()
        {
            Dictionary<string, object> vars = new()
	            { ["inv"] = null };
            TinyLang.Run<TestLang_Extended>("in Inventory inv\nout string o = \"\"\nlist<float> l = alloc [0.5, 2]\no = alloc \"l=\" + l + \" inv=\" + inv + \" t=\" + true", vars);
            Assert.That(vars["o"], Is.EqualTo("l=[0.5, 2] inv=none t=true"));
        }

        // ---- Members -------------------------------------------------------------------------

        [TestCase("Span s = (1, 2)\nfloat f = s.max", "Span has no property 'max'")]
        [TestCase("Span s = (1, 2)\nbool b = s.Contains", "'Contains' is a method of Span: call it with ( )")]
        [TestCase("Span s = (1, 2)\nfloat f = s.width()", "'width' is a property of Span, not a method")]
        [TestCase("Span s = (1, 2)\nbool b = s.Has(1)", "Span has no method 'Has'")]
        [TestCase("Span s = (1, 2)\ns.width = 1", "'Span.width' is read-only")]
        [TestCase("Span s = (1, 2)\n(s + 1).min = 1", "'min' can only be set on a variable")]
        [TestCase("Span s = (1, 2)\nbool b = s.Contains(1, 2)", "'Span.Contains' takes 1 argument, but 2 were given")]
        [TestCase("float f = (1, 2).width", "The type of this vector literal is unknown")]
        public void MemberErrors(string code, string error)
        {
            TestUtil.AssertSingleError(TestUtil.Method(code, Lang.Schema), error);
        }

        [Test]
        public void MembersChainAndPrint()
        {
            CompileResult r = TestUtil.Method("Span s = (1, 2)\nfloat f = (s + 1).width\nbool b = (s + f).Contains(s.min)", Lang.Schema);
            TestUtil.AssertOk(r);
            Assert.That(AstPrinter.Print(((VariableDeclaration)r.Script.Statements[2]).Initializer), Is.EqualTo("(s + f).Contains(s.min)"));
        }

        // ---- link ---------------------------------------------------------------------------

        const string RefCode = "in int bonus = 0\nout int total = 0\nlink Inventory bag\ntotal = bag.gold + bonus";

        [Test]
        public void RefIsFilledFromTheRunVariables()
        {
            Dictionary<string, object> vars = new()
	            { ["bonus"] = 5, ["bag"] = new Inventory { gold = 10 } };
            TinyLang.Run<TestLang_Extended>(RefCode, vars);
            Assert.That(vars["total"], Is.EqualTo(15));
        }

        [Test]
        public void RefMustBeGivenWithItsType()
        {
            ArgumentException missing = Assert.Throws<ArgumentException>(() =>
                TinyLang.Run<TestLang_Extended>(RefCode, new()
	                { ["bonus"] = 5 }));
            Assert.That(missing.Message, Does.Contain("'bag'"));

            ArgumentException wrong = Assert.Throws<ArgumentException>(() =>
                TinyLang.Run<TestLang_Extended>(RefCode, new()
	                { ["bonus"] = 5, ["bag"] = "not a bag" }));
            Assert.That(wrong.Message, Is.EqualTo("'bag' expects Inventory, got String"));
        }

        [Test]
        public void RefIsFilledFromTheTinyMethodRefs()
        {
            TinyMethod<TestLang_Extended, int, int> m = new(RefCode);
            m.Refs["bag"] = new Inventory { gold = 10 };
            Assert.That(m.Run(1), Is.EqualTo(11));
            m.Refs["bag"] = new Inventory { gold = 100 };
            Assert.That(m.Run(1), Is.EqualTo(101));
        }

        sealed class TestRefs : IRefProvider
        {
            public readonly Dictionary<string, object> values = new();

            public bool TryGetRef(string name, TinyType type, out object value) => values.TryGetValue(name, out value);
        }

        [Test]
        public void RefCollectionsAreBuiltFromAnyCSharpCollection()
        {
            TinyMethod<TestLang_Extended, None, (int count, int gold)> m = new(
                "out int count = 0\nout int gold = 0\nlink list<Inventory> bags\nlink map<int, Inventory> byId\n" +
                "count = bags.Count\ngold = bags[0].gold + bags[2].gold + byId[7].gold");
            TestRefs refs = new();
            refs.values["bags"] = new List<object> { new Inventory { gold = 1 }, "not a bag", new Inventory { gold = 2 } };
            refs.values["byId"] = new Dictionary<string, object> { ["7"] = new Inventory { gold = 100 } };
            m.RefProvider = refs;
            Assert.That(m.Run(default), Is.EqualTo((3, 103)));
        }

        [Test]
        public void ARefListOfItsOwnTypeIsShared()
        {
            TinyMethod<TestLang_Extended, None, int> m = new("out int result = 0\nlink list<Inventory> bags\nresult = bags.Count");
            List<Inventory> bags = new() { new Inventory() };
            m.Refs["bags"] = bags;
            Assert.That(m.Run(default), Is.EqualTo(1));
            bags.Add(new Inventory());
            Assert.That(m.Run(default), Is.EqualTo(2));
        }

        // ---- TinyMethod ---------------------------------------------------------------------

        [Test]
        public void TinyMethodRunDebugPausesAtBreakpoints()
        {
            TinyMethod<TestLang_Extended, int, int> m = new("in int n = 0\nout int result = 0\nresult = n\nresult += 1");
            m.Breakpoints.Add(4);
            Assert.That(m.Run(1), Is.EqualTo(2));

            m.RunDebug(10);
            Assert.That(m.IsPaused, Is.True);
            Assert.That(m.Execution.BreakpointLine, Is.EqualTo(4));
            Assert.Throws<InvalidOperationException>(() => { int unused = m.Result; });
            m.Continue();
            Assert.That(m.IsDone, Is.True);
            Assert.That(m.Result, Is.EqualTo(11));
        }

        [Test]
        public void TinyMethodRunsWithTuples()
        {
            TinyMethod<TestLang_Extended, (int a, int b), (int sum, string text)> m = new(
                "in int a = 0\nin int b = 0\nout int sum = 0\nout string text = \"\"\nsum = a + b\ntext = alloc a + \"+\" + b");
            Assert.That(m.Run((2, 3)), Is.EqualTo((5, "2+3")));
            Assert.That(m.Run((10, -4)), Is.EqualTo((6, "10+-4")));
            Assert.That(m.Status, Is.EqualTo(ExecutionStatus.Finished));
        }

        [Test]
        public void TinyMethodThrowsOnErrors()
        {
            TinyMethod<TestLang_Extended, int, int> m = new("in int n = 0\nout int result = 0\nresult = nope");
            InvalidOperationException compile = Assert.Throws<InvalidOperationException>(() => m.Run(1));
            Assert.That(compile.Message, Does.Contain("Line 3: Unknown name 'nope'"));

            m.Source = "in int n = 0\nout int result = 0\nresult = 10 / n";
            InvalidOperationException runtime = Assert.Throws<InvalidOperationException>(() => m.Run(0));
            Assert.That(runtime.Message, Does.Contain("Division by zero"));
            Assert.That(m.Run(5), Is.EqualTo(2));

            m.Source = "in int n = 0\nout int result = 0\nwait Countdown(n)";
            InvalidOperationException waits = Assert.Throws<InvalidOperationException>(() => m.Run(1));
            Assert.That(waits.Message, Does.Contain("TinyCoroutine"));
        }

        [Test]
        public void TinyMethodReportsABadSignature()
        {
            TinyMethod<TestLang_Extended, double, int> m = new("in float x = 0\nout int result = 0");
            InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => m.Run(1.0));
            Assert.That(e.Message, Does.Contain("Double is not registered"));
        }

        // ---- TinyCoroutine ------------------------------------------------------------------

        [Test]
        public void TinyCoroutineIsTickedByTheHost()
        {
            TinyCoroutine<TestLang_Extended, int, int> c = new(
                "in int from = 0\nout int result = 0\nwait Countdown(from)\nwait Seconds(0.5)\nresult = from * 10");
            c.Run(3);
            Assert.That(c.IsRunning, Is.True);
            Assert.That(Lang.logged, Is.EqualTo(new[] { "tick 3" }));
            Assert.Throws<InvalidOperationException>(() => { int unused = c.Result; });

            c.Pause();
            c.Tick(10);
            Assert.That(c.IsPaused, Is.True);
            Assert.That(Lang.logged.Count, Is.EqualTo(1));
            c.Continue();

            for (int i = 0; i < 100 && !c.IsDone; i++) c.Tick(0.25f);
            Assert.That(c.IsDone, Is.True);
            Assert.That(Lang.logged, Is.EqualTo(new[] { "tick 3", "tick 2", "tick 1" }));
            Assert.That(c.Result, Is.EqualTo(30));
        }

        [Test]
        public void TinyCoroutineCanBeStoppedAndRestarted()
        {
            TinyCoroutine<TestLang_Extended, int, int> c = new(
                "in int n = 0\nout int result = 0\nwait Seconds(1)\nresult = n");
            c.Run(1);
            c.Stop();
            Assert.That(c.Status, Is.EqualTo(ExecutionStatus.Stopped));
            Assert.That(c.IsDone, Is.False);

            c.Run(2);
            Assert.That(c.Tick(1.5f), Is.EqualTo(ExecutionStatus.Finished));
            Assert.That(c.Result, Is.EqualTo(2));
        }

        [Test]
        public void ARestartKeepsTheValues()
        {
            TinyCoroutine<TestLang_Extended, None, int> c = new("out int result = 0\nint runs\nruns += 1\nresult = runs\nwait Seconds(1)");
            c.Run(default);
            c.Run(default);
            c.Tick(2);
            Assert.That(c.Result, Is.EqualTo(2));
        }

        [Test]
        public void ProgressIsReportedOncePerTickAndOneAtTheEnd()
        {
            TinyCoroutine<TestLang_Extended, None, None> c = new("prog = 0.25\nprog = 0.5\nwait Frame()\nprog = 0.75\nwait Frame()");
            List<float> reported = new();
            c.ProgressChanged += reported.Add;
            c.Run(default);
            c.Tick(0.1f);
            Assert.That(c.Progress, Is.EqualTo(0.75f));
            c.Tick(0.1f);
            Assert.That(reported, Is.EqualTo(new[] { 0.5f, 0.75f, 1f }));
            Assert.That(c.Progress, Is.EqualTo(1f));
        }

        [Test]
        public void AWaitSiteReusesItsWait()
        {
            TinyCoroutine<TestLang_Extended, None, None> c = new("for (int i = 0; i < 3; i++)\n\twait Frame()\n\twait Seconds(1)");
            c.Run(default);
            TinyWait frame = c.Execution.CurrentWait;
            c.Tick(0.1f);
            TinyWait seconds = c.Execution.CurrentWait;
            c.Tick(1);
            Assert.That(c.Execution.CurrentWait, Is.SameAs(frame));
            c.Tick(0.1f);
            Assert.That(c.Execution.CurrentWait, Is.SameAs(seconds));
            Assert.That(((SecondsWait)seconds).Elapsed, Is.EqualTo(0));
        }

        [Test]
        public void OnEndIsCalledWhenTheRunFinishes()
        {
            TinyCoroutine<TestLang_Extended, None, None> c = new("wait Seconds(1)");
            bool ended = false;
            c.Run(default, () => ended = true);
            Assert.That(ended, Is.False);
            c.Tick(2);
            Assert.That(ended, Is.True);
        }
    }
}
