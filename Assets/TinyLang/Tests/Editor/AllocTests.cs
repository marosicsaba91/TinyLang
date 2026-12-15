using System.Collections.Generic;
using NUnit.Framework;
using Tiny.Runtime;
using static Tiny.Compiler.Tests.RunUtil;
using static Tiny.Compiler.Tests.TestUtil;

namespace Tiny.Compiler.Tests
{
    public sealed class Box
    {
        public float w, h;
        public static int made;

        public Box(float w, float h)
        {
            this.w = w;
            this.h = h;
            made++;
        }
    }

    public sealed class Tag
    {
        public readonly string name;
        public Tag(string name) => this.name = name;
    }

    public struct Vec
    {
        public float x, y;
        public Vec(float x, float y) { this.x = x; this.y = y; }
    }

    public sealed class Mover
    {
        public Vec pos, step = new(1, 2);
    }

    public class AllocTestLang : TinyLang
    {
        public static int counted;

        protected override void Define(TinyLangBuilder b)
        {
            b.AddType<Box>().Constructor((float w, float h) => new Box(w, h), (Box box, float w, float h) =>
            {
                box.w = w;
                box.h = h;
            });
            b.AddProperty("w", (Box box) => box.w);
            b.AddType<Tag>().Constructor((string name, int n) => new Tag(name + n));
            b.AddProperty("name", (Tag t) => t.name);
            b.AddValueType<Vec>().Constructor((float x, float y) => new Vec(x, y));
            b.AddProperty("x", (Vec v) => v.x);
            b.AddOperator(BinaryOperator.Add, (Vec a, Vec c) => new Vec(a.x + c.x, a.y + c.y));
            b.AddClass<Mover>();
            b.AddProperty("pos", (Mover m) => m.pos, (Mover m, Vec v) => m.pos = v);
            b.AddProperty("step", (Mover m) => m.step);
            b.AddFunction("NewMover", () => new Mover());
            b.AddFunction("Largest", (System.ReadOnlySpan<float> v) =>
            {
                float m = v[0];
                foreach (float f in v) m = System.Math.Max(m, f);
                return m;
            });
            b.AddFunction("Pick", (int i, System.ReadOnlySpan<string> names) => names[i]);
            b.AddFunction("Count", (System.ReadOnlySpan<int> v) => counted += v.Length);
        }
    }

    public class AllocTests
    {
        static LanguageSchema Lang => TinyLang.Get<AllocTestLang>().Schema;

        static object Out(string source) => RunOk(source, Lang).outputs[0];

        static CompileResult Compile(string source) => Method(source, Lang);

        [Test]
        public void EveryHeapAllocationIsMarked()
        {
            AssertSingleError(Compile("list<int> a = [1, 2]"), "This [ ] literal makes a new collection on the heap: write 'alloc' before it");
            AssertSingleError(Compile("list<int> a = []"), "write 'alloc'");
            AssertSingleError(Compile("log \"hp: \" + 3"), "This builds a new string on the heap");
            AssertSingleError(Compile("log 1"), "'log' turns this int into a new string on the heap: write 'alloc' before it");
            AssertSingleError(Compile("string s = \"a\"\ns += \"b\""), "'+=' builds a new string");
            AssertSingleError(Compile("Box b = (1, 2)"), "This makes a new Box on the heap");
            AssertSingleError(Compile("list<list<int>> a = alloc [[1]]\na.Add([2])"), "This [ ] literal makes a new collection");
            AssertOk(Compile("list<int> a = alloc [1, 2]\nlog alloc \"hp: \" + a.Count\nstring s = \"a\"\ns += alloc \"b\"\nBox b = alloc (1, 2)"));
            AssertOk(Compile("list<list<int>> a = alloc [[1], [2, 3]]\nlog alloc 1\nstring s = \"text\"\nlog s"));
        }

        [Test]
        public void AllocWhereNothingIsMadeIsAWarning()
        {
            AssertWarning(Compile("int a = alloc 1 + 2"), "Nothing here is made on the heap");
        }

        [Test]
        public void ReuseIsOnlyForAVariablesCollectionOrResettableObject()
        {
            AssertSingleError(Compile("list<int> a = alloc [1]\na.AddAll(reuse [2])"), "'reuse' refills");
            AssertSingleError(Compile("string s = reuse \"a\" + 1"), "A string can't be refilled");
            AssertSingleError(Compile("Tag t = reuse (\"a\", 1)"), "'Tag' has no reset registered from C#");
            AssertSingleError(Compile("int i = reuse 1"), "'reuse' refills a collection literal or a class object");
            AssertOk(Compile("list<int> a = reuse [1]\na = reuse [2, 3]\nBox b = reuse (1, 2)\nmap<string, int> m = reuse [\"a\": 1]"));
        }

        [Test]
        public void ReuseRefillsTheSameCollection()
        {
            CompiledScript script = CompileOk("out list<int> o\nlist<int> a = reuse [1, 2, 3]\no = a", Lang);
            Execution run = new(script);
            run.Start();
            run.RunToEnd();
            List<int> first = (List<int>)run.GetOutputs()[0];
            run.Start();
            run.RunToEnd();
            Assert.That(run.GetOutputs()[0], Is.SameAs(first));
            Assert.That(first, Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(Out("out string o\nlist<int> a = alloc [1]\nlist<int> b = a\na = reuse [5, 6]\no = alloc \"\" + b"), Is.EqualTo("[5, 6]"));
        }

        [Test]
        public void ReuseResetsTheObject()
        {
            Box.made = 0;
            Assert.That(Out("out float o\nBox b = reuse (1, 2)\nb = reuse (3, 4)\no = b.w"), Is.EqualTo(3f));
            Assert.That(Box.made, Is.EqualTo(1));
        }

        [Test]
        public void VariadicCollectionMethods()
        {
            Assert.That(Out("out string o\nlist<int> a = alloc []\na.Add(1, 2, 3)\na.Add(4)\nlist<int> b = alloc [9]\na.AddAll(b)\no = alloc \"\" + a"),
                Is.EqualTo("[1, 2, 3, 4, 9]"));
            Assert.That(Out("out string o\nlist<int> a = alloc [7, 8]\na.Reset(1, 2)\no = alloc \"\" + a"), Is.EqualTo("[1, 2]"));
            Assert.That(Out("out string o\nset<int> s = alloc [1]\ns.Add(1, 2)\nset<int> t = alloc [3]\ns.AddAll(t)\ns.Reset(5, 6)\no = alloc \"\" + s.Count + s.Contains(5)"),
                Is.EqualTo("2true"));
            Assert.That(Out("out string o\nmap<string, int> m = alloc [\"x\": 1]\nm.Reset(\"a\": 1, \"b\": 2)\nm.Merge(\"b\": 3, \"c\": 4)\n" +
                            "map<string, int> n = alloc [\"d\": 5]\nm.AddAll(n)\nm.MergeAll(n)\no = alloc \"\" + m"),
                Is.EqualTo("[\"a\": 1, \"b\": 3, \"c\": 4, \"d\": 5]"));
            AssertError(Compile("list<int> a = alloc []\na.Add(alloc [1, 2])"), "No version of");
            AssertError(Compile("list<int> a = alloc []\na.Reset()"), "argument");
        }

        [Test]
        public void ForInAndStructPropertiesAllocateNothingOnARerun()
        {
            CompiledScript script = CompileOk("in Mover m\nout float o\nlist<int> a = reuse [1, 2, 3]\nmap<string, float> f = reuse [\"a\": 1]\n" +
                "for (int i in a)\n\tm.pos += m.step\nfor (string k, float v in f)\n\to += v\no = m.pos.x", Lang);
            Mover mover = new();
            Execution run = new(script);
            run.Start([mover]);
            run.RunToEnd();
            run.Start([mover]);
            run.RunToEnd();
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            run.Start([mover]);
            run.RunToEnd();
            Assert.That(System.GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(200));
            Assert.That(mover.pos.x, Is.EqualTo(9f));
        }

        [Test]
        public void VariadicCSharpFunctionsTakeASpan()
        {
            Assert.That(Out("out float o\no = Largest(1, 7, 3.5)"), Is.EqualTo(7f));
            Assert.That(Out("out string o\no = Pick(1, \"a\", \"b\", \"c\")"), Is.EqualTo("b"));
            AssertError(Compile("float f = Largest()"), "argument");
            AllocTestLang.counted = 0;
            CompiledScript script = CompileOk("Count(1, 2, 3)\nfloat m = Largest(1, 2)", Lang);
            Execution run = new(script);
            run.Start();
            run.RunToEnd();
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            run.Start();
            run.RunToEnd();
            Assert.That(System.GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(200)); // 0 on .NET and in a Unity script eval; Unity's test runner reads 24 here
            Assert.That(AllocTestLang.counted, Is.EqualTo(6));
        }

        [Test]
        public void AddingTheSameKeyTwiceInOneCallAddsNothing()
        {
            MethodResult r = Run("out int o\nmap<string, int> m = alloc []\nm.Add(\"a\": 1, \"a\": 2)", Lang);
            Assert.That(r.error.message, Does.Contain("nothing was added"));
        }

        [Test]
        public void VariadicAddAllocatesNothingOnARerun()
        {
            CompiledScript script = CompileOk("list<int> a = reuse [1, 2]\na.Add(3, 4, 5)\nmap<int, float> m = reuse [1: 2]\nm.Merge(2: 3, 4: 5)", Lang);
            Execution run = new(script);
            run.Start();
            run.RunToEnd();
            run.Start();
            run.RunToEnd();
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            run.Start();
            run.RunToEnd();
            Assert.That(System.GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(200));
        }
    }
}
