using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Tiny.Runtime;

namespace Tiny.Compiler.Tests
{
    /// <summary>A stand-in for a real IStats implementation.</summary>
    sealed class FakeStats
    {
        public float attack;
        public float armor;
        public readonly List<TinyVector2> pushes = new();
        public override string ToString() => "Stats";
    }

    /// <summary>
    /// A minimal registration stub: the combat language of the design doc with implementations, until the
    /// real TinyLang / TinyLangBuilder exists.
    /// </summary>
    sealed class CombatRuntime
    {
        public readonly LanguageSchema lang;
        public readonly List<string> log = new();
        public float time = 10;

        public CombatRuntime()
        {
            lang = TestUtil.TestTinyLang_Combat();
            TinyType v2 = lang.FindType("Vector2");
            v2.FindProperty("x").getter.Implement(a => ((TinyVector2)a[0]).x);
            v2.FindProperty("y").getter.Implement(a => ((TinyVector2)a[0]).y);
            TinyType stats = lang.FindType("IStats");
            stats.hostType = typeof(FakeStats);
            Fn("Attack", stats).Implement(a => ((FakeStats)a[0]).attack);
            Fn("Armor", stats).Implement(a => ((FakeStats)a[0]).armor);
            Fn("Push", stats, v2).Implement(a => { ((FakeStats)a[0]).pushes.Add((TinyVector2)a[1]); return null; });
            Fn("Log", TinyType.@string, TinyType.@float).Implement(a => { log.Add((string)a[0] + " " + ValueText.Float((float)a[1])); return null; });
            lang.FindGlobal("time").Implement(() => time);
        }

        FunctionSymbol Fn(string name, params TinyType[] parameters) =>
            lang.FindFunctions(name).Single(f => f.parameters.SequenceEqual(parameters));
    }

    static class RunUtil
    {
        public static CompiledScript CompileOk(string source, LanguageSchema lang, ScriptKind kind = ScriptKind.Method)
        {
            CompiledScript script = CompiledScript.Compile(source, lang, new()
	            { Kind = kind, WarnUnusedVariables = false }, out CompileResult r);
            Assert.That(script, Is.Not.Null, "Expected the script to compile:\n" + TestUtil.Dump(r));
            return script;
        }

        public static MethodResult Run(string source, LanguageSchema lang, params object[] inputs)
        {
            CompiledScript script = CompileOk(source, lang);
            return MethodRunner.Run(script, inputs.Length == 0 ? null : inputs);
        }

        public static MethodResult RunOk(string source, LanguageSchema lang, params object[] inputs)
        {
            MethodResult r = Run(source, lang, inputs);
            Assert.That(r.status, Is.EqualTo(ExecutionStatus.Finished), r.error?.ToString());
            return r;
        }

        /// <summary>Evaluates one expression into an [Out] of the given type.</summary>
        public static object Eval(string type, string expression, LanguageSchema lang = null)
        {
            string defaultValue = type == "string" ? "\"\"" : type == "bool" ? "false" : type.StartsWith("Vector2") ? "(0, 0)" : type.StartsWith("Vector3") ? "(0, 0, 0)" : "0";
            string source = $"[In] int i3 = 3\n[In] int i7 = 7\n[In] float f2 = 2.5\n[In] bool yes = true\n[In] bool no = false\n[Out] {type} o = {defaultValue}\no = {expression}";
            return RunOk(source, lang ?? new CombatRuntime().lang).outputs[0];
        }
    }
}
