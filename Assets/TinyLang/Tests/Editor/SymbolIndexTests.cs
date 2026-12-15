using System.Linq;
using NUnit.Framework;

namespace Tiny.Compiler.Tests
{
    public class SymbolIndexTests
    {
        static SymbolIndex Index(string code, out LanguageSchema lang)
        {
            lang = new CombatRuntime().lang;
            CompileResult result = TinyCompiler.Compile(code, lang);
            Assert.That(result.Success, Is.True, string.Join("\n", result.Diagnostics));
            return SymbolIndex.Build(result.Script, lang);
        }

        [Test]
        public void VariableReferences()
        {
            string code = "in float a\nfloat b = a * 2\nif (b > 1)\n\tb += a\nfor (int i = 0; i < 3; i++)\n\tb = b + i";
            SymbolIndex index = Index(code, out _);
            SymbolReference at = index.At(code.IndexOf("b =", System.StringComparison.Ordinal));
            Assert.That(at.Symbol, Is.InstanceOf<VariableSymbol>());
            Assert.That(index.ReferencesTo(at.Symbol).Count(), Is.EqualTo(5));
            Assert.That(index.DeclarationOf(at.Symbol).Span.Start, Is.EqualTo(code.IndexOf("b =", System.StringComparison.Ordinal)));
            object a = index.At(code.IndexOf("a\n", System.StringComparison.Ordinal)).Symbol;
            Assert.That(index.ReferencesTo(a).Select(r => r.Span.Start),
                Is.EqualTo(Enumerable.Range(0, code.Length).Where(i => code[i] == 'a' && !char.IsLetter(code[i - 1]) && (i + 1 == code.Length || !char.IsLetter(code[i + 1])))));
            Assert.That(index.ReferencesTo(index.At(code.IndexOf("i =", System.StringComparison.Ordinal)).Symbol).Count(), Is.EqualTo(4));
        }

        [Test]
        public void TypesFunctionsAndMembers()
        {
            string code = "link IStats s\nVector2 v = (1, 2)\nfloat x = v.x + Attack(s) + time\nlist<int> l = alloc []";
            SymbolIndex index = Index(code, out LanguageSchema lang);
            Assert.That(index.At(code.IndexOf("Vector2", System.StringComparison.Ordinal)).Symbol, Is.SameAs(lang.FindType("Vector2")));
            Assert.That(index.At(code.IndexOf("x +", System.StringComparison.Ordinal)).Symbol, Is.SameAs(lang.FindType("Vector2").FindProperty("x")));
            Assert.That(index.At(code.IndexOf("Attack", System.StringComparison.Ordinal)).Symbol, Is.InstanceOf<FunctionSymbol>());
            Assert.That(index.At(code.IndexOf("time", System.StringComparison.Ordinal)).Symbol, Is.SameAs(lang.FindGlobal("time")));
            Assert.That(index.At(code.IndexOf("list", System.StringComparison.Ordinal)).Symbol, Is.EqualTo("list"));
            Assert.That(index.At(code.IndexOf("int>", System.StringComparison.Ordinal)).Symbol, Is.SameAs(TinyType.@int));
        }
    }
}
