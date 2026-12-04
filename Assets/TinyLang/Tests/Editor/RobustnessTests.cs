using System;
using System.Text;
using NUnit.Framework;
using static Tiny.Compiler.Tests.TestUtil;

namespace Tiny.Compiler.Tests
{
    /// <summary>Bad input never throws and never produces an internal compiler error.</summary>
    public class RobustnessTests
    {
        static void Survives(string source)
        {
            CompileResult r = null;
            Assert.DoesNotThrow(() => r = Coroutine(source), source);
            AssertNoInternalError(r);
            Assert.DoesNotThrow(() => r = Method(source, LevelLang()), source);
            AssertNoInternalError(r);
            foreach (Diagnostic d in r.Diagnostics)
            {
                Assert.That(d.Line, Is.GreaterThanOrEqualTo(1), d.ToString());
                Assert.That(d.Column, Is.GreaterThanOrEqualTo(1), d.ToString());
                Assert.That(d.Span.Start, Is.InRange(0, source.Length), d.ToString());
                Assert.That(d.Span.End, Is.InRange(0, source.Length), d.ToString());
            }
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   \n\n  ")]
        [TestCase("(")]
        [TestCase(")")]
        [TestCase("{")]
        [TestCase("}")]
        [TestCase("[")]
        [TestCase("[In]")]
        [TestCase("[In] int")]
        [TestCase("[In] int a =")]
        [TestCase("[Out] int a = @Ref")]
        [TestCase("int")]
        [TestCase("int a =")]
        [TestCase("a +=")]
        [TestCase("if")]
        [TestCase("if (")]
        [TestCase("if (true")]
        [TestCase("if (true) {")]
        [TestCase("if (true)\n\tx = 1\nelse")]
        [TestCase("if (true)\n\tx = 1\nelse if")]
        [TestCase("if (true)\n\t\t\tx = 1\n\ty = 2\nelse")]
        [TestCase("\t\tx = 1\n\ty = 2\nz = 3")]
        [TestCase("  x = 1\n \t y = 2")]
        [TestCase("for")]
        [TestCase("for (")]
        [TestCase("for (int i = 0")]
        [TestCase("for (int i = 0;")]
        [TestCase("for (int i = 0; i < 3")]
        [TestCase("for (int i = 0; i < 3; i += 1")]
        [TestCase("for (int i = 0; i < 3; i += 1)")]
        [TestCase("for (int i = 0; i < 3; int j = 1)\n\tx = 1")]
        [TestCase("for (int i = 0; i < 3; i++\n\tx++")]
        [TestCase("x++ ++ --")]
        [TestCase("++")]
        [TestCase("while (")]
        [TestCase("fork")]
        [TestCase("fork {")]
        [TestCase("task t = fork")]
        [TestCase("task t = fork\n\ttask u = fork\n\t\tWaitFrame()")]
        [TestCase("x = a ? b")]
        [TestCase("x = a ? b :")]
        [TestCase("x = ? :")]
        [TestCase("x = (1, )")]
        [TestCase("x = (,)")]
        [TestCase("x = F(,)")]
        [TestCase("x = F(1,")]
        [TestCase("\"unterminated")]
        [TestCase("@")]
        [TestCase("@@@@")]
        [TestCase("Log(\"\\")]
        [TestCase("}}}{{{")]
        [TestCase(")))(((")]
        [TestCase(";;;;")]
        [TestCase("else else else")]
        [TestCase("int int int = int")]
        [TestCase("Vector2 v = ((1, 2), (3, 4))")]
        [TestCase("Vector2 v = (1, 2) + (3, 4)")]
        [TestCase("x = -(1, 2)")]
        [TestCase("x = !(1, 2)")]
        [TestCase("bool b = (1, 2) == (1, 2)")]
        [TestCase("Log(\"\" + (true ? (1, 2) : (3, 4)))")]
        [TestCase("WaitAll()")]
        [TestCase("Stop(1, 2)")]
        [TestCase("task t = fork\n\tWaitAll(t)")]
        [TestCase("\0\u0001ÿ￿")]
        [TestCase("ü = 3")]
        public void EdgeCases(string source)
        {
            Survives(source ?? "");
            Assert.DoesNotThrow(() => TinyCompiler.Compile(null, LevelLang()));
        }

        [Test]
        public void DeepNestingIsRejectedWithoutStackOverflow()
        {
            int n = 100000;
            Survives("x = " + new string('(', n) + "1" + new string(')', n));
            StringBuilder ifs = new StringBuilder();
            for (int i = 0; i < 1000; i++) ifs.Append('\t', i).Append("if (true)\n");
            Survives(ifs.ToString());
            Survives(Repeat("if (true)\n", n));
            Survives("x = " + Repeat("!", n) + "true");
            Survives("x = " + Repeat("-", n) + "1");
            Survives("x = " + Repeat("F(", n));
            Survives(Repeat("fork {", n));
            Survives("x = " + Repeat("a ? ", n) + "1" + Repeat(" : 2", n));
        }

        [Test]
        public void LongFlatInputIsFine()
        {
            // Long left-associative chains: rejected as too complex past the limit, never a crash.
            Survives("x = 1" + Repeat(" + 1", 100000));
            Survives("x = a" + Repeat(" & a", 100000));
            Survives(Repeat("Log(\"x\")\n", 20000));
            Survives("if (a)\n\tx = 1\n" + Repeat("else if (a)\n\tx = 1\n", 10000));
        }

        [Test]
        public void ReasonablyDeepCodeStillCompiles()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < 40; i++) sb.Append('\t', i).Append("if (true)\n");
            string ifs = sb.Append('\t', 40).Append("WaitFrame()\n").ToString();
            AssertClean(Coroutine(ifs));
            string sum = "[Out] int o = 0\no = 1" + Repeat(" + 1", 100);
            AssertClean(Method(sum));
        }

        [Test]
        public void RandomMutationsOfTheDocExampleNeverThrow()
        {
            Random rng = new Random(12345);
            string baseText = DocExampleTests.WaveScript;
            const string alphabet = "(){}[];,.?:+-*/%!&|=<>\"@ \n\tabcxyz019_";
            for (int iteration = 0; iteration < 1500; iteration++)
            {
                StringBuilder sb = new StringBuilder(baseText);
                int edits = 1 + rng.Next(8);
                for (int e = 0; e < edits; e++)
                {
                    int pos = rng.Next(sb.Length + 1);
                    switch (rng.Next(3))
                    {
                        case 0:
                            if (pos < sb.Length) sb.Remove(pos, Math.Min(1 + rng.Next(6), sb.Length - pos));
                            break;
                        case 1:
                            sb.Insert(pos, alphabet[rng.Next(alphabet.Length)]);
                            break;
                        default:
                            if (sb.Length > 0)
                            {
                                int from = rng.Next(sb.Length);
                                int len = Math.Min(1 + rng.Next(20), sb.Length - from);
                                sb.Insert(pos, sb.ToString(from, len));
                            }
                            break;
                    }
                }
                Survives(sb.ToString());
            }
        }

        [Test]
        public void MutatedScriptsThatCompileRunWithoutInternalErrors()
        {
            const string baseText = "[In] int n = 5\n[In] float f = 2.5\n[In] bool b = true\n[Out] int o = 0\n[Out] string s = \"\"\n" +
                                    "for (int i = 0; i < n; i++)\n\tif (i % 2 == 0 & b)\n\t\to += i * 2\n\telse if (f > i)\n\t\to -= 1\n" +
                                    "int k = 3\nwhile (k > 0)\n\tk--\n\ts += \"\" + k + f / k\no = Max(o, 0) + (b ? 1 : 2)\n";
            Random rng = new Random(4242);
            LanguageSchema lang = new CombatRuntime().lang;
            int ran = 0;
            for (int iteration = 0; iteration < 3000; iteration++)
            {
                StringBuilder sb = new StringBuilder(baseText);
                int edits = 1 + rng.Next(3);
                for (int e = 0; e < edits; e++)
                {
                    int pos = rng.Next(sb.Length);
                    if (rng.Next(2) == 0) sb.Remove(pos, 1);
                    else sb.Insert(pos, "0123456789+-*/%<>=!&|()-"[rng.Next(24)]);
                }
                Runtime.CompiledScript script = Runtime.CompiledScript.Compile(sb.ToString(), lang);
                if (script == null) continue;
                ran++;
                Runtime.MethodResult r = null;
                Assert.DoesNotThrow(() => r = Runtime.MethodRunner.Run(script, null, new Runtime.ExecutionOptions { MaxSteps = 2000 }), sb.ToString());
                if (r.Error != null)
                    Assert.That(r.Error.Message, Does.Not.StartWith("Internal runtime error"), sb + "\n" + r.Error);
            }
            Assert.That(ran, Is.GreaterThan(100));
        }

        [Test]
        public void RandomTokenSoupNeverThrows()
        {
            Random rng = new Random(777);
            string[] words =
            {
                "if", "else", "while", "for", "fork", "true", "false", "@Ref", "[In]", "[Out]", "int", "float",
                "bool", "string", "Vector2", "Vector3", "task", "ILight", "x", "y", "time", "Max", "WaitSeconds",
                "WaitAll", "Stop", "Spawn", "Log", "(", ")", "{", "}", "[", "]", "++", "--", "\t", "\n\t", "\n\t\t", ",", ";", "?", ":", "+", "-", "*",
                "/", "%", "!", "&", "&&", "|", "||", "=", "+=", "-=", "*=", "/=", "==", "!=", "<", "<=", ">", ">=",
                "1", "2.5", "\"s\"", "\n", "\n", "\n",
            };
            for (int iteration = 0; iteration < 1500; iteration++)
            {
                StringBuilder sb = new StringBuilder();
                int n = rng.Next(60);
                for (int k = 0; k < n; k++) sb.Append(words[rng.Next(words.Length)]).Append(' ');
                Survives(sb.ToString());
            }
        }

        static string Repeat(string s, int n)
        {
            StringBuilder sb = new StringBuilder(s.Length * n);
            for (int i = 0; i < n; i++) sb.Append(s);
            return sb.ToString();
        }
    }
}
