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

        static SymbolIndex WeatherIndex(string code, CompileOptions options, out VariableSymbol[] variables)
        {
            LanguageSchema lang = TinyLang.Get(typeof(Tiny.Docs.WeatherLang)).Schema;
            CompileResult result = TinyCompiler.Compile(code, lang, options);
            Assert.That(result.Success, Is.True, string.Join("\n", result.Diagnostics));
            variables = result.Variables.ToArray();
            return SymbolIndex.Build(result.Script, lang);
        }

        static readonly CompileOptions ReturnsBool = new() { expectedOutputs = new[] { TinyType.@bool } };

        [Test]
        public void ReturnAndLogLinesAreRenamed()
        {
            string code = "link state<Weather> sky\nlink state<bool> slow\nbool wet = sky == .Rain\nlog alloc wet\nreturn wet & slow & sky != .Sun";
            SymbolIndex index = WeatherIndex(code, ReturnsBool, out _);
            // The rename is offered on a name in a return line.
            SymbolReference inReturn = index.At(code.LastIndexOf("sky", System.StringComparison.Ordinal));
            Assert.That(SymbolIndex.CanRename(inReturn?.Symbol), Is.True);
            VariableSymbol sky = (VariableSymbol)inReturn.Symbol;
            Assert.That(index.RenameError(code, sky, "weather", ReturnsBool), Is.Null);
            Assert.That(index.Renamed(code, sky, "weather"),
                Is.EqualTo("link state<Weather> weather\nlink state<bool> slow\nbool wet = weather == .Rain\nlog alloc wet\nreturn wet & slow & weather != .Sun"));

            VariableSymbol wet = (VariableSymbol)index.At(code.IndexOf("wet", System.StringComparison.Ordinal)).Symbol;
            Assert.That(index.RenameError(code, wet, "rainy", ReturnsBool), Is.Null);
            Assert.That(index.Renamed(code, wet, "rainy"), Does.Contain("log alloc rainy\nreturn rainy & slow"));
        }

        [Test]
        public void RenameErrors()
        {
            string code = "link state<Weather> sky\nlink state<bool> slow\nreturn slow & sky == .Rain";
            SymbolIndex index = WeatherIndex(code, ReturnsBool, out VariableSymbol[] variables);
            VariableSymbol sky = variables.First(v => v.name == "sky");
            Assert.That(index.RenameError(code, sky, "slow", ReturnsBool), Is.EqualTo("'slow' is already declared on line 1"));
            Assert.That(index.RenameError(code, sky, "two words", ReturnsBool), Is.EqualTo("'two words' is not a name"));
            Assert.That(index.RenameError(code, sky, "if", ReturnsBool), Is.EqualTo("'if' is not a name"));
            Assert.That(index.RenameError(code, sky, "sky", ReturnsBool), Is.Null);
        }

        [Test]
        public void AnErrorTheCodeHadDoesNotStopTheRename()
        {
            // The code's own error names the variable: after the rename it names the new name, and that is no new error.
            LanguageSchema lang = TinyLang.Get(typeof(Tiny.Docs.WeatherLang)).Schema;
            string code = "map<string, int> m = alloc [\"a\": 1]\nfor (string k, int a in m)\n\ta = 2\nreturn true";
            CompileResult result = TinyCompiler.Compile(code, lang, ReturnsBool);
            Assert.That(result.Success, Is.False);
            SymbolIndex index = SymbolIndex.Build(result.Script, lang);
            VariableSymbol a = (VariableSymbol)index.At(code.IndexOf("a in", System.StringComparison.Ordinal)).Symbol;
            Assert.That(index.RenameError(code, a, "b", ReturnsBool), Is.Null);
        }
    }
}
