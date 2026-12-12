using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Tiny.Runtime;

namespace Tiny.Compiler.Tests
{
    /// <summary>Languages and helpers shared by the tests.</summary>
    static class TestUtil
    {
        /// <summary>The combat language of the design doc, section 2 (as a schema; the Unity tests have it as TestTinyLang_Combat).</summary>
        public static LanguageSchema TestTinyLang_Combat()
        {
            LanguageSchema b = TinyLibrary.AddMathBasics(TestVectors.AddVectors(new()));
            TinyType f = TinyType.@float, v2 = b.FindType("Vector2"), s = TinyType.@string;
            b.AddProperty(v2, "x", f, false);
            b.AddProperty(v2, "y", f, false);
            TinyType stats = b.AddReferenceType("IStats");
            b.AddFunction("Attack", f, stats);
            b.AddFunction("Armor", f, stats);
            b.AddFunction("Push", TinyType.@void, stats, v2);
            b.AddFunction("Log", TinyType.@void, s, f);
            b.AddGlobal("time", f);
            return AddFrame(b);
        }

        /// <summary>wait Frame(): Unity's, for the tests (the core has none): over at the next tick.</summary>
        public static LanguageSchema AddFrame(LanguageSchema b)
        {
            b.AddWait("Frame").hostData = (WaitStart)(_ => new NextTickWait());
            return b;
        }

        /// <summary>The LevelLang used by the coroutine examples (sections 5.1 and 5.4).</summary>
        public static LanguageSchema LevelLang()
        {
            LanguageSchema b = TinyLibrary.AddMathBasics(TestVectors.AddVectors(new()));
            TinyType f = TinyType.@float, i = TinyType.@int, s = TinyType.@string;
            TinyType spawn = b.AddReferenceType("ISpawnPoint");
            TinyType enemy = b.AddReferenceType("IEnemy");
            TinyType light = b.AddReferenceType("ILight");
            TinyType door = b.AddReferenceType("IDoor");
            b.AddReferenceType("ITimeSetting");
            b.AddFunction("Flash", TinyType.@void, light, f);
            b.AddCoroutine("Spawn", spawn, enemy, i, f);
            b.AddCoroutine("OpenSlowly", door);
            b.AddFunction("IsOpen", TinyType.@bool, door);
            b.AddFunction("Log", TinyType.@void, s);
            b.AddGlobal("time", f);
            return AddFrame(b);
        }

        public static CompileResult Method(string source, LanguageSchema lang = null) =>
            TinyCompiler.Compile(source, lang ?? TestTinyLang_Combat(), new()
	            { Kind = ScriptKind.Method });

        public static CompileResult Coroutine(string source, LanguageSchema lang = null) =>
            TinyCompiler.Compile(source, lang ?? LevelLang(), new()
	            { Kind = ScriptKind.Coroutine });

        public static string Dump(CompileResult r) =>
            r.Diagnostics.Count == 0 ? "(no diagnostics)" : string.Join("\n", r.Diagnostics.Select(d => d.ToString()));

        public static void AssertClean(CompileResult r)
        {
            Assert.That(r.Diagnostics.Count, Is.EqualTo(0), Dump(r));
            Assert.That(r.Success, Is.True);
        }

        public static void AssertOk(CompileResult r)
        {
            Assert.That(r.Success, Is.True, Dump(r));
        }

        /// <summary>Asserts exactly one error, containing <paramref name="fragment"/>, optionally at a line and column.</summary>
        public static Diagnostic AssertSingleError(CompileResult r, string fragment, int line = -1, int column = -1)
        {
            List<Diagnostic> errors = r.Errors.ToList();
            Assert.That(errors.Count, Is.EqualTo(1), Dump(r));
            return AssertError(r, fragment, line, column);
        }

        /// <summary>Asserts there is an error containing <paramref name="fragment"/>, optionally at a line and column.</summary>
        public static Diagnostic AssertError(CompileResult r, string fragment, int line = -1, int column = -1)
        {
            Assert.That(r.Success, Is.False, "Expected an error. " + Dump(r));
            Diagnostic d = r.Errors.FirstOrDefault(e => e.Message.Contains(fragment));
            Assert.That(d, Is.Not.Null, $"No error contains \"{fragment}\".\n{Dump(r)}");
            if (line >= 0) Assert.That(d.Line, Is.EqualTo(line), "line of: " + d);
            if (column >= 0) Assert.That(d.Column, Is.EqualTo(column), "column of: " + d);
            return d;
        }

        public static Diagnostic AssertWarning(CompileResult r, string fragment)
        {
            Diagnostic d = r.Warnings.FirstOrDefault(e => e.Message.Contains(fragment));
            Assert.That(d, Is.Not.Null, $"No warning contains \"{fragment}\".\n{Dump(r)}");
            return d;
        }

        public static void AssertNoInternalError(CompileResult r)
        {
            Assert.That(r.Diagnostics.Any(d => d.Message.StartsWith("Internal compiler error")), Is.False, Dump(r));
        }
    }
}
