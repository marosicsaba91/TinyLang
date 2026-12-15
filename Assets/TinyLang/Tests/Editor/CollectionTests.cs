using System.Collections.Generic;
using NUnit.Framework;
using Tiny.Runtime;
using static Tiny.Compiler.Tests.RunUtil;

namespace Tiny.Compiler.Tests
{
    public class CollectionTests
    {
        static LanguageSchema Lang() => new CombatRuntime().lang;

        static object Out(string source, params object[] inputs) => RunOk(source, Lang(), inputs).outputs[0];

        static MethodResult Fails(string source) => Run(source, Lang());

        // ---- List ---------------------------------------------------------------------------

        [Test]
        public void ListLiteralIndexAndCount()
        {
            Assert.That(Out("out int o\nlist<int> l = alloc [4, 5, 6]\no = l[1] * 10 + l.Count"), Is.EqualTo(53));
        }

        [Test]
        public void ListLiteralConvertsItemsToTheTargetType()
        {
            Assert.That(Out("out float o\nlist<float> l = alloc [1, 2.5]\no = l[0] + l[1]"), Is.EqualTo(3.5f));
        }

        [Test]
        public void ListMethods()
        {
            const string src = "out string o\nlist<int> l = alloc []\nl.Add(3)\nl.Add(5)\nl.Insert(0, 1)\nl.Remove(5)\nl.Add(9)\nl.RemoveAt(1)\n" +
                               "o = alloc l + \" \" + l.Contains(9) + \" \" + l.IndexOf(9) + \" \" + l.IndexOf(7)";
            Assert.That(Out(src), Is.EqualTo("[1, 9] true 1 -1"));
        }

        [Test]
        public void IndexAssignmentAndCompound()
        {
            Assert.That(Out("out string o\nlist<int> l = alloc [1, 2, 3]\nl[0] = 7\nl[1] += 5\nl[2]++\no = alloc \"\" + l"), Is.EqualTo("[7, 7, 4]"));
        }

        [Test]
        public void AssignmentSharesTheList()
        {
            Assert.That(Out("out int o\nlist<int> a = alloc [1]\nlist<int> b = a\nb.Add(2)\no = a.Count"), Is.EqualTo(2));
        }

        [Test]
        public void ADeclarationWithoutValueIsAnEmptyList()
        {
            Assert.That(Out("out int o = 5\nlist<string> l\nl.Add(\"x\")\no = l.Count"), Is.EqualTo(1));
        }

        [Test]
        public void IndexOutOfRangeIsARuntimeError()
        {
            MethodResult r = Fails("out int o\nlist<int> l = alloc [1, 2]\no = l[2]");
            Assert.That(r.status, Is.EqualTo(ExecutionStatus.Failed));
            Assert.That(r.error.message, Does.Contain("Index 2 is out of range: the list has 2 items"));
        }

        [Test]
        public void NestedLists()
        {
            Assert.That(Out("out int o\nlist<list<int>> g = alloc [[1, 2], [3]]\ng[1].Add(4)\no = g[1][1] + g.Count"), Is.EqualTo(6));
        }

        [Test]
        public void ForInGoesOverACopyWhenChangedThroughAnotherName()
        {
            const string src = "out int o\nlist<int> l = alloc [1, 2, 3]\nlist<int> same = l\nfor (int x in l)\n\to += x\n\tsame.Add(x)\no = o * 100 + l.Count";
            Assert.That(Out(src), Is.EqualTo(606));
        }

        [Test]
        public void ForInOverALiteral()
        {
            Assert.That(Out("out float o\nfor (float x in alloc [1, 2.5])\n\to += x"), Is.EqualTo(3.5f));
        }

        [Test]
        public void ForInStepsOncePerItemPlusStartAndEnd()
        {
            CompiledScript script = CompileOk("list<int> l = alloc [1, 2]\nint s\nfor (int x in l)\n\ts += x", Lang());
            var e = new Execution(script);
            e.Start();
            int steps = 0;
            while (e.Step()) steps++;
            // l, s, take the items, (item, body) twice, the end check
            Assert.That(steps + 1, Is.EqualTo(2 + 1 + 4 + 1));
        }

        [Test]
        public void RowsTakeAndGiveCSharpLists()
        {
            var given = new List<int> { 1, 2 };
            MethodResult r = RunOk("in list<int> xs\nout list<int> ys = alloc []\nxs.Add(3)\nfor (int x in xs)\n\tys.Add(x * 2)", Lang(), given);
            Assert.That(given, Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(r.outputs[0], Is.EqualTo(new List<int> { 2, 4, 6 }));
        }

        [Test]
        public void RowDefaultLiteral()
        {
            Assert.That(Out("in list<int> xs = alloc [4, 5]\nout int o = 0\no = xs[1]"), Is.EqualTo(5));
        }

        [Test]
        public void ListEqualityIsIdentity()
        {
            Assert.That(Out("out string o\nlist<int> a = alloc [1]\nlist<int> b = alloc [1]\nlist<int> c = a\no = alloc \"\" + (a == b) + (a == c)"), Is.EqualTo("falsetrue"));
        }

        // ---- Map ----------------------------------------------------------------------------

        [Test]
        public void MapLiteralReadWriteAndMethods()
        {
            const string src = "out string o\nmap<string, int> m = alloc [\"a\": 1, \"b\": 2]\nm.Add(\"c\": 3)\nm[\"a\"] += 10\n" +
                               "m.Merge(\"d\": 4)\nm.Merge(\"d\": 5, \"e\": 6)\nm.Add(\"f\": 7)\nm[\"c\"] = 30\nm.Remove(\"b\")\n" +
                               "o = alloc m + \" \" + m.Count + \" \" + m.ContainsKey(\"b\")";
            Assert.That(Out(src), Is.EqualTo("[\"a\": 11, \"c\": 30, \"d\": 5, \"e\": 6, \"f\": 7] 5 false"));
        }

        [Test]
        public void IndexingAMissingKeyOnlyChanges()
        {
            MethodResult r = Fails("out int o\nmap<string, int> m = alloc []\nm[\"x\"] = 1");
            Assert.That(r.error.message, Does.Contain("The map has no key \"x\": add it with Add or Merge"));
        }

        [Test]
        public void AddingAKeyTwiceIsARuntimeError()
        {
            MethodResult r = Fails("out int o\nmap<string, int> m = alloc [\"x\": 1]\nm.Add(\"x\": 2)");
            Assert.That(r.error.message, Does.Contain("The map already has the key \"x\""));
        }

        [Test]
        public void AddingSeveralIsAllOrNothing()
        {
            MethodResult r = Fails("out int o\nmap<string, int> m = alloc [\"x\": 1]\nm.Add(\"y\": 2, \"x\": 3)");
            Assert.That(r.error.message, Does.Contain("nothing was added"));
            Assert.That(Out("out string o\nmap<string, int> m = alloc [\"x\": 1]\nmap<string, int> n = alloc [\"x\": 2, \"y\": 3]\nm.MergeAll(n)\no = alloc \"\" + m"),
                Is.EqualTo("[\"x\": 2, \"y\": 3]"));
        }

        [Test]
        public void MissingKeyIsARuntimeError()
        {
            MethodResult r = Fails("out int o\nmap<string, int> m = alloc []\no = m[\"x\"]");
            Assert.That(r.error.message, Does.Contain("The map has no key \"x\""));
        }

        [Test]
        [TestCase("for (string k in m)\n\to += alloc k", "ab")]
        [TestCase("for (pair<string, int> p in m)\n\to += alloc p.key + p.value", "a1b2")]
        [TestCase("for (pair<string k, int v> p in m)\n\to += alloc k + v + p.value", "a11b22")]
        [TestCase("for (pair<string k, int> p in m)\n\to += alloc k + p.value", "a1b2")]
        [TestCase("for (string k, int v in m)\n\to += alloc k + v", "a1b2")]
        public void ForInOverAMap(string loop, string expected)
        {
            string src = "out string o\nmap<string, int> m = alloc [\"a\": 1, \"b\": 2]\n" + loop;
            Assert.That(Out(src), Is.EqualTo(expected));
        }

        // ---- pair ---------------------------------------------------------------------------

        [Test]
        public void PairsAreWrittenKeyColonValue()
        {
            const string src = "out string o\npair<string, int> p = \"x\": 3\nlist<pair<string, int>> l = alloc [p, (\"y\": 4)]\n" +
                               "for (pair<string, int> q in l)\n\to += alloc q.key + q.value\no += alloc \" \" + p";
            Assert.That(Out(src), Is.EqualTo("x3y4 \"x\": 3"));
        }

        [TestCase("pair<string, float> p = \"a\": 4\no = alloc \"\" + p.value", "4")]
        [TestCase("bool c = true\npair<string, int> p = \"a\": c ? 1 : 2\no = alloc \"\" + p.value", "1")]
        [TestCase("bool c = false\npair<string, int> p = c ? (\"a\": 1) : (\"b\": 2)\no = p.key", "b")]
        [TestCase("list<pair<string, int>> l = alloc [\"a\": 1, \"b\": 2]\no = alloc \"\" + l.Count + l[1].key", "2b")]
        [TestCase("pair<string, int> p = \"a\": 1\nmap<string, int> m = alloc []\nm.Add(p)\nm.Merge(\"a\": 5)\no = alloc \"\" + m", "[\"a\": 5]")]
        public void PairLiterals(string body, string expected)
        {
            Assert.That(Out("out string o\n" + body), Is.EqualTo(expected));
        }

        // ---- Set ----------------------------------------------------------------------------

        [Test]
        public void SetLiteralAndMethods()
        {
            const string src = "out string o\nset<int> s = alloc [1, 2, 2, 3]\ns.Add(3)\ns.Remove(1)\nint sum\nfor (int x in s)\n\tsum += x\n" +
                               "o = alloc s.Count + \" \" + s.Contains(2) + \" \" + s.Contains(1) + \" \" + sum";
            Assert.That(Out(src), Is.EqualTo("2 true false 5"));
        }

        // ---- Together -----------------------------------------------------------------------

        /// <summary>The code of the Collections sample.</summary>
        public const string Grades = "in list<int> scores\nout int best = 0\nout list<int> passed = alloc []\nout map<string, int> grades = alloc []\n" +
                                     "set<int> seen = alloc []\nfor (int s in scores)\n\tif (seen.Contains(s))\n\t\tlog alloc \"again\" + \" \" + s\n\tseen.Add(s)\n" +
                                     "\tif (s > best)\n\t\tbest = s\n\tif (s >= 50)\n\t\tpassed.Add(s)\n" +
                                     "\tstring g = s >= 90 ? \"A\" : s >= 70 ? \"B\" : s >= 50 ? \"C\" : \"F\"\n" +
                                     "\tif (grades.ContainsKey(g))\n\t\tgrades[g] += 1\n\telse\n\t\tgrades.Add(g: 1)";

        [Test]
        public void GradesSample()
        {
            var runtime = new CombatRuntime();
            MethodResult r = RunOk(Grades, runtime.lang, new List<int> { 52, 91, 77, 38, 66, 91 });
            Assert.That(r.outputs[0], Is.EqualTo(91));
            Assert.That(r.outputs[1], Is.EqualTo(new List<int> { 52, 91, 77, 66, 91 }));
            Assert.That(r.outputs[2], Is.EqualTo(new Dictionary<string, int> { ["C"] = 2, ["A"] = 2, ["B"] = 1, ["F"] = 1 }));
            Assert.That(runtime.log, Is.EqualTo(new[] { "again 91" }));
        }

        // ---- Compile errors -----------------------------------------------------------------

        [TestCase("list<int> l = [1, 2.5]", "Cannot convert float to int")]
        [TestCase("list l", "A list needs its item type")]
        [TestCase("List<int> l", "The collections are lowercase: write list<int>")]
        [TestCase("Map<string, List<int>> m", "write map<string, List<int>>")]
        [TestCase("map<int> m", "A map needs its key and value types")]
        [TestCase("int<int> m", "'int' has no type arguments")]
        [TestCase("map<string, int> m = [1, 2]", "A map literal has 'key: value' items")]
        [TestCase("list<int> l = [\"a\": 1]", "'key: value' items make a map")]
        [TestCase("int n = [1, 2].Count", "The type of this literal is unknown here")]
        [TestCase("set<int> s = alloc [1]\nint n = s[0]", "A set has no order")]
        [TestCase("list<int> l = alloc []\nint n = l[\"a\"]", "Cannot convert string to int")]
        [TestCase("list<int> l = alloc []\nfor (float x in l)\n\tl.Add(1)", "so declare 'x' as int")]
        [TestCase("map<string, int> m = alloc []\nfor (int x in m)\n\tm.Clear()", "gives its keys or its pairs")]
        [TestCase("map<string, int> m = alloc []\nfor (pair<int, int> p in m)\n\tm.Clear()", "so declare 'p' as pair<string, int>")]
        [TestCase("map<string, int> m = alloc []\nfor (string k, int v in m)\n\tk = \"x\"", "names a part of the loop's pair")]
        [TestCase("map<string, int> m = alloc []\nfor (pair<string k, int v> p in m)\n\tv += 1", "names a part of the loop's pair")]
        [TestCase("pair<int> p", "A pair needs its key and value types")]
        [TestCase("pair<int, int> p = pair(1, 2)", "A pair is written key: value")]
        [TestCase("pair<int, int> p = (1, 2)", "A pair is written key: value")]
        [TestCase("map<string, int> m = alloc []\nm.Add(\"a\", 1)", "Add")]
        [TestCase("Vector2 v = 1: 2", "A pair literal (key: value) can't be a Vector2")]
        [TestCase("int pair = 1", "is a type name")]
        [TestCase("list<int> l = alloc []\nl.Count = 3", "is read-only")]
        [TestCase("int list = 3", "is a type name")]
        [TestCase("list<int> l = alloc []\nfor (int x in l)\n\tl.Add(x)", "'l' can't change inside a 'for … in' loop over it")]
        [TestCase("list<int> l = alloc []\nfor (int x in l)\n\tif (x > 1)\n\t\tl[0] = 1", "'l' can't change inside")]
        [TestCase("map<string, int> m = alloc []\nfor (string k, int v in m)\n\tm.Remove(k)", "'m' can't change inside")]
        public void CompileErrors(string source, string fragment)
        {
            TestUtil.AssertError(TestUtil.Method(source, Lang()), fragment);
        }

        [Test]
        public void ParsesNestedGenericTypes()
        {
            TestUtil.AssertOk(TestUtil.Method("map<string, list<int>> m = alloc [\"a\": [1, 2]]\nint n = m[\"a\"][1]", Lang()));
        }
    }
}
