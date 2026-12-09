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
            Assert.That(Out("[Out] int o\nList<int> l = [4, 5, 6]\no = l[1] * 10 + l.Count"), Is.EqualTo(53));
        }

        [Test]
        public void ListLiteralConvertsItemsToTheTargetType()
        {
            Assert.That(Out("[Out] float o\nList<float> l = [1, 2.5]\no = l[0] + l[1]"), Is.EqualTo(3.5f));
        }

        [Test]
        public void ListMethods()
        {
            const string src = "[Out] string o\nList<int> l = []\nl.Add(3)\nl.Add(5)\nl.Insert(0, 1)\nl.Remove(5)\nl.Add(9)\nl.RemoveAt(1)\n" +
                               "o = l + \" \" + l.Contains(9) + \" \" + l.IndexOf(9) + \" \" + l.IndexOf(7)";
            Assert.That(Out(src), Is.EqualTo("[1, 9] true 1 -1"));
        }

        [Test]
        public void IndexAssignmentAndCompound()
        {
            Assert.That(Out("[Out] string o\nList<int> l = [1, 2, 3]\nl[0] = 7\nl[1] += 5\nl[2]++\no = \"\" + l"), Is.EqualTo("[7, 7, 4]"));
        }

        [Test]
        public void AssignmentSharesTheList()
        {
            Assert.That(Out("[Out] int o\nList<int> a = [1]\nList<int> b = a\nb.Add(2)\no = a.Count"), Is.EqualTo(2));
        }

        [Test]
        public void ADeclarationWithoutValueIsAnEmptyList()
        {
            Assert.That(Out("[Out] int o = 5\nList<string> l\nl.Add(\"x\")\no = l.Count"), Is.EqualTo(1));
        }

        [Test]
        public void IndexOutOfRangeIsARuntimeError()
        {
            MethodResult r = Fails("[Out] int o\nList<int> l = [1, 2]\no = l[2]");
            Assert.That(r.status, Is.EqualTo(ExecutionStatus.Failed));
            Assert.That(r.error.message, Does.Contain("Index 2 is out of range: the list has 2 items"));
        }

        [Test]
        public void NestedLists()
        {
            Assert.That(Out("[Out] int o\nList<List<int>> g = [[1, 2], [3]]\ng[1].Add(4)\no = g[1][1] + g.Count"), Is.EqualTo(6));
        }

        [Test]
        public void ForInGoesOverACopyWhenChangedThroughAnotherName()
        {
            const string src = "[Out] int o\nList<int> l = [1, 2, 3]\nList<int> same = l\nfor (int x in l)\n\to += x\n\tsame.Add(x)\no = o * 100 + l.Count";
            Assert.That(Out(src), Is.EqualTo(606));
        }

        [Test]
        public void ForInOverALiteral()
        {
            Assert.That(Out("[Out] float o\nfor (float x in [1, 2.5])\n\to += x"), Is.EqualTo(3.5f));
        }

        [Test]
        public void ForInStepsOncePerItemPlusStartAndEnd()
        {
            CompiledScript script = CompileOk("List<int> l = [1, 2]\nint s\nfor (int x in l)\n\ts += x", Lang());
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
            MethodResult r = RunOk("[In] List<int> xs\n[Out] List<int> ys = []\nxs.Add(3)\nfor (int x in xs)\n\tys.Add(x * 2)", Lang(), given);
            Assert.That(given, Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(r.outputs[0], Is.EqualTo(new List<int> { 2, 4, 6 }));
        }

        [Test]
        public void RowDefaultLiteral()
        {
            Assert.That(Out("[In] List<int> xs = [4, 5]\n[Out] int o = 0\no = xs[1]"), Is.EqualTo(5));
        }

        [Test]
        public void ListEqualityIsIdentity()
        {
            Assert.That(Out("[Out] string o\nList<int> a = [1]\nList<int> b = [1]\nList<int> c = a\no = \"\" + (a == b) + (a == c)"), Is.EqualTo("falsetrue"));
        }

        // ---- Map ----------------------------------------------------------------------------

        [Test]
        public void MapLiteralReadWriteAndMethods()
        {
            const string src = "[Out] string o\nMap<string, int> m = [\"a\": 1, \"b\": 2]\nm[\"c\"] = 3\nm[\"a\"] += 10\nm.Remove(\"b\")\n" +
                               "o = m + \" \" + m.Count + \" \" + m.ContainsKey(\"b\")";
            Assert.That(Out(src), Is.EqualTo("[\"a\": 11, \"c\": 3] 2 false"));
        }

        [Test]
        public void MissingKeyIsARuntimeError()
        {
            MethodResult r = Fails("[Out] int o\nMap<string, int> m = []\no = m[\"x\"]");
            Assert.That(r.error.message, Does.Contain("The map has no key \"x\""));
        }

        [Test]
        [TestCase("for (string k in m)\n\to += k", "ab")]
        [TestCase("for (pair<string, int> p in m)\n\to += p.key + p.value", "a1b2")]
        [TestCase("for (pair<string k, int v> p in m)\n\to += k + v + p.value", "a11b22")]
        [TestCase("for (pair<string k, int> p in m)\n\to += k + p.value", "a1b2")]
        [TestCase("for (string k, int v in m)\n\to += k + v", "a1b2")]
        public void ForInOverAMap(string loop, string expected)
        {
            string src = "[Out] string o\nMap<string, int> m = [\"a\": 1, \"b\": 2]\n" + loop;
            Assert.That(Out(src), Is.EqualTo(expected));
        }

        // ---- pair ---------------------------------------------------------------------------

        [Test]
        public void PairsAreMadeLikeVectors()
        {
            const string src = "[Out] string o\npair<string, int> p = (\"x\", 3)\nList<pair<string, int>> l = [p, pair(\"y\", 4)]\n" +
                               "for (pair<string, int> q in l)\n\to += q.key + q.value\no += \" \" + p";
            Assert.That(Out(src), Is.EqualTo("x3y4 \"x\": 3"));
        }

        // ---- Set ----------------------------------------------------------------------------

        [Test]
        public void SetLiteralAndMethods()
        {
            const string src = "[Out] string o\nSet<int> s = [1, 2, 2, 3]\ns.Add(3)\ns.Remove(1)\nint sum\nfor (int x in s)\n\tsum += x\n" +
                               "o = s.Count + \" \" + s.Contains(2) + \" \" + s.Contains(1) + \" \" + sum";
            Assert.That(Out(src), Is.EqualTo("2 true false 5"));
        }

        // ---- Together -----------------------------------------------------------------------

        /// <summary>The code of the Collections sample.</summary>
        public const string Grades = "[In] List<int> scores\n[Out] int best = 0\n[Out] List<int> passed = []\n[Out] Map<string, int> grades = []\n" +
                                     "Set<int> seen = []\nfor (int s in scores)\n\tif (seen.Contains(s))\n\t\tLog(\"again\", s)\n\tseen.Add(s)\n" +
                                     "\tif (s > best)\n\t\tbest = s\n\tif (s >= 50)\n\t\tpassed.Add(s)\n" +
                                     "\tstring g = s >= 90 ? \"A\" : s >= 70 ? \"B\" : s >= 50 ? \"C\" : \"F\"\n" +
                                     "\tif (grades.ContainsKey(g))\n\t\tgrades[g] += 1\n\telse\n\t\tgrades[g] = 1";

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

        [TestCase("List<int> l = [1, 2.5]", "Cannot convert float to int")]
        [TestCase("List l", "A List needs its item type")]
        [TestCase("Map<int> m", "A Map needs its key and value types")]
        [TestCase("int<int> m", "'int' has no type arguments")]
        [TestCase("Map<string, int> m = [1, 2]", "A Map literal has 'key: value' items")]
        [TestCase("List<int> l = [\"a\": 1]", "'key: value' items make a Map")]
        [TestCase("int n = [1, 2].Count", "The type of this literal is unknown here")]
        [TestCase("Set<int> s = [1]\nint n = s[0]", "A Set has no order")]
        [TestCase("List<int> l = []\nint n = l[\"a\"]", "Cannot convert string to int")]
        [TestCase("List<int> l = []\nfor (float x in l)\n\tl.Add(1)", "so declare 'x' as int")]
        [TestCase("Map<string, int> m = []\nfor (int x in m)\n\tm.Clear()", "gives its keys or its pairs")]
        [TestCase("Map<string, int> m = []\nfor (pair<int, int> p in m)\n\tm.Clear()", "so declare 'p' as pair<string, int>")]
        [TestCase("Map<string, int> m = []\nfor (string k, int v in m)\n\tk = \"x\"", "names a part of the loop's pair")]
        [TestCase("Map<string, int> m = []\nfor (pair<string k, int v> p in m)\n\tv += 1", "names a part of the loop's pair")]
        [TestCase("pair<int> p", "A pair needs its key and value types")]
        [TestCase("int a = 1\npair<int, int> p = pair(a)", "pair(key, value) takes 2 values")]
        [TestCase("int pair = 1", "is a type name")]
        [TestCase("List<int> l = []\nl.Count = 3", "is read-only")]
        [TestCase("int List = 3", "is a type name")]
        [TestCase("List<int> l = []\nfor (int x in l)\n\tl.Add(x)", "'l' can't change inside a 'for … in' loop over it")]
        [TestCase("List<int> l = []\nfor (int x in l)\n\tif (x > 1)\n\t\tl[0] = 1", "'l' can't change inside")]
        [TestCase("Map<string, int> m = []\nfor (string k, int v in m)\n\tm.Remove(k)", "'m' can't change inside")]
        public void CompileErrors(string source, string fragment)
        {
            TestUtil.AssertError(TestUtil.Method(source, Lang()), fragment);
        }

        [Test]
        public void ParsesNestedGenericTypes()
        {
            TestUtil.AssertOk(TestUtil.Method("Map<string, List<int>> m = [\"a\": [1, 2]]\nint n = m[\"a\"][1]", Lang()));
        }
    }
}
