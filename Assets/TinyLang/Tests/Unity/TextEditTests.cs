using Unity.Scripting.LifecycleManagement;
using System.Collections.Generic;
using NUnit.Framework;

namespace Tiny.Unity.Tests
{
    /// <summary>The Inspector's single text: in the [In] / [Out] lines only names and default values may change.</summary>
    // Static caches and session state that may outlive a Play-mode change (runs are stopped on it).
    [NoAutoStaticsCleanup]
    public class TextEditTests
    {
        static readonly List<TinyRow> Ins = new List<TinyRow>
        {
            new TinyRow { name = "hitDir", value = "(1, 0)", typeName = "Vector2" },
            new TinyRow { name = "target", value = "@UniRef", typeName = "IStats" },
        };

        static readonly List<TinyRow> Outs = new List<TinyRow>
        {
            new TinyRow { name = "damage", value = "0", typeName = "float" },
        };

        const string Code = "damage = 1\nLog(\"x\", damage)";

        static string Text => TinyScriptField.BuildSource(Ins, Outs, Code, out _);

        static bool Edit(string after, out string[] names, out string[] values, out string code) =>
            TinyScriptField.TrySplitEdit(Text, after, Ins, Outs, out names, out values, out code);

        [Test]
        public void TheTextIsTheRowsThenTheCode()
        {
            Assert.That(Text, Is.EqualTo("[In] Vector2 hitDir = (1, 0)\n[In] IStats target = @UniRef\n[Out] float damage = 0\n" + Code));
        }

        [Test]
        public void NamesAndValuesCanBeEdited()
        {
            Assert.That(Edit(Text.Replace("hitDir", "direction"), out string[] names, out _, out string code), Is.True);
            Assert.That(names, Is.EqualTo(new[] { "direction", "target", "damage" }));
            Assert.That(code, Is.EqualTo(Code));

            Assert.That(Edit(Text.Replace("(1, 0)", "(2, 5.5)"), out _, out string[] values, out _), Is.True);
            Assert.That(values[0], Is.EqualTo("(2, 5.5)"));

            Assert.That(Edit(Text.Replace("float damage = 0", "float damage = "), out _, out values, out _), Is.True);
            Assert.That(values[2], Is.EqualTo(""));
        }

        [Test]
        public void CodeEditsPassThrough()
        {
            Assert.That(Edit(Text + "\nWaitFrame()", out string[] names, out _, out string code), Is.True);
            Assert.That(code, Is.EqualTo(Code + "\nWaitFrame()"));
            Assert.That(names[0], Is.EqualTo("hitDir"));
            // Enter at the end of the last row line inserts an empty first code line.
            Assert.That(Edit(Text.Replace("= 0\n", "= 0\n\n"), out _, out _, out code), Is.True);
            Assert.That(code, Is.EqualTo("\n" + Code));
        }

        [TestCase("[In] Vector3 hitDir = (1, 0)", "the type")]
        [TestCase("[Out] Vector2 hitDir = (1, 0)", "the side")]
        [TestCase("[In] Vector2 hitDir (1, 0)", "the =")]
        [TestCase("[In] Vector2 hit Dir = (1, 0)", "a space in the name")]
        [TestCase("[In] Vector2 hitDir = (1,\n0)", "a line break")]
        public void LockedPartsCantChange(string firstLine, string what)
        {
            string after = Text.Replace("[In] Vector2 hitDir = (1, 0)", firstLine);
            Assert.That(Edit(after, out _, out _, out _), Is.False, what);
        }

        [Test]
        public void AnUniRefValueIsLocked()
        {
            Assert.That(Edit(Text.Replace("= @UniRef", "= 3"), out _, out _, out _), Is.False);
        }

        [Test]
        public void AnEditCantTouchRowsAndCodeAtOnce()
        {
            // Deleting from inside the last row line into the code.
            string text = Text;
            int from = text.IndexOf("= 0", System.StringComparison.Ordinal);
            int to = text.IndexOf("Log", System.StringComparison.Ordinal);
            Assert.That(Edit(text.Remove(from, to - from), out _, out _, out _), Is.False);
            // Deleting the line break between the rows and the code.
            Assert.That(Edit(text.Replace("= 0\ndamage", "= 0damage"), out _, out _, out _), Is.False);
        }

        [Test]
        public void ARowWithoutAValueHasNoEquals()
        {
            var ins = new List<TinyRow> { new TinyRow { name = "c", value = "", typeName = "Color", noValue = true } };
            var outs = new List<TinyRow>();
            string text = TinyScriptField.BuildSource(ins, outs, "", out _);
            Assert.That(text, Is.EqualTo("[In] Color c\n"));
            Assert.That(TinyScriptField.TrySplitEdit(text, "[In] Color tint\n", ins, outs, out string[] names, out _, out _), Is.True);
            Assert.That(names[0], Is.EqualTo("tint"));
            Assert.That(TinyScriptField.TrySplitEdit(text, "[In] Color c = 1\n", ins, outs, out _, out _, out _), Is.False);
        }
    }
}
