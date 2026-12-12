using System.Collections;
using System.Collections.Generic;
using Tiny.Runtime;

namespace Tiny.Compiler.Tests
{
    /// <summary>A host object scripts only see as a handle: they reach it through the functions of <see cref="TestLang_Extended"/>.</summary>
    public class Inventory
    {
        public int gold;
        public readonly List<string> items = new();
    }

    /// <summary>A host value type, written in scripts as a literal: Span s = (1, 5).</summary>
    public struct Span
    {
        public readonly float min;
        public readonly float max;

        public Span(float min, float max)
        {
            this.min = min;
            this.max = max;
        }
    }

    /// <summary>
    /// The core test language. It proves the extension API without an engine: the math basics
    /// (TinyLibrary.AddMathBasics) plus a custom reference type, a custom value type with a constructor
    /// and an operator, custom functions, a global, a blocking C# coroutine and its own Log that is
    /// captured instead of written to the console.
    /// </summary>
    public class TestLang_Extended : TinyLang
    {
        /// <summary>What the scripts' Log wrote, in order. The instance is shared (TinyLang.Get), so tests clear it.</summary>
        public readonly List<string> logged = new();

        /// <summary>The value of the "clock" global.</summary>
        public float clock;

        public override string DisplayName => "Extended test language";

        protected override void Define(TinyLangBuilder b)
        {
            TinyLibrary.AddMathBasics(b);
            b.AddFunction("Log", (object value) => Log(b.Text(value)));
            b.AddFunction("Log", (object text, object value) => Log(b.Text(text) + " " + b.Text(value)));
            b.AddFunction("Describe", (object value) => value == null ? "none" : value.ToString());
            b.AddFunction("DivMod", (int value, int by) => (value / by, value % by));

            b.AddClass<Inventory>();
            b.AddProperty("gold", (Inventory inv) => inv.gold, (Inventory inv, int gold) => inv.gold = gold);
            b.AddMethod("Give", (Inventory inv, string item) => inv.items.Add(item));
            b.AddProperty("Items", (Inventory inv) => inv.items);
            b.AddMethod("Pay", (Inventory inv, int amount) =>
            {
                if (inv.gold < amount) return false;
                inv.gold -= amount;
                return true;
            });

            b.AddValueType<Span>()
                .Constructor((float min, float max) => new(min, max))
                .Text(s => ValueText.Float(s.min) + ".." + ValueText.Float(s.max));
            b.AddProperty("min", (Span s) => s.min, (Span s, float min) => new Span(min, s.max));
            b.AddProperty("width", (Span s) => s.max - s.min);
            b.AddMethod("Contains", (Span s, float x) => x >= s.min && x <= s.max);
            b.AddOperator(BinaryOperator.Add, (Span s, float d) => new Span(s.min + d, s.max + d));

            b.AddGlobal("clock", () => clock);

            b.AddCoroutine("Countdown", (int from) => Countdown(from));
            b.AddWait("Frame", () => new NextTickWait());
        }

        void Log(string text) => logged.Add(text);

        /// <summary>Logs every step and waits one second after each.</summary>
        IEnumerator Countdown(int from)
        {
            for (int i = from; i > 0; i--)
            {
                Log("tick " + i);
                yield return 1f;
            }
        }
    }
}
