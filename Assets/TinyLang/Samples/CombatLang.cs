using System.Collections;
using Tiny.Compiler;
using UnityEngine;

namespace Tiny.Samples
{
    /// <summary>Something that can be hit. Scripts only see it as a handle passed to the functions below.</summary>
    public interface IStats
    {
        float Attack { get; }
        float Armor { get; }
        void Push(Vector2 force);
    }

    /// <summary>The CombatLang of the design doc (section 2): what damage scripts may use.</summary>
    public class CombatLang : TinyLang
    {
        protected override void Define(TinyLangBuilder b)
        {
            b.UseStandardLibrary(); // Min Max Clamp Abs Round Select
            b.AddType<Vector2>().Constructor((float x, float y) => new Vector2(x, y));
            b.AddFunction("X", (Vector2 v) => v.x);
            b.AddFunction("Y", (Vector2 v) => v.y);
            b.AddOperator(BinaryOperator.Add, (Vector2 x, Vector2 y) => x + y);
            b.AddOperator(BinaryOperator.Multiply, (Vector2 v, float f) => v * f);
            b.AddOperator(UnaryOperator.Negate, (Vector2 v) => -v);

            b.AddInterface<IStats>(); // an opaque handle
            b.AddFunction("Attack", (IStats s) => s.Attack);
            b.AddFunction("Armor", (IStats s) => s.Armor);
            b.AddFunction("Push", (IStats s, Vector2 force) => s.Push(force));

            b.AddFunction("Log", (string text) => Debug.Log(text));
            b.AddFunction("Log", (string text, float value) => Debug.Log($"{text} {value}"));
            b.AddGlobal("time", () => Time.time); // read-only global

            // A blocking C# coroutine: a TinyCoroutine waits for it (a TinyMethod may not call it).
            b.AddCoroutine("Shake", (float seconds) => Shake(seconds));
        }

        static IEnumerator Shake(float seconds)
        {
            Debug.Log("Shaking...");
            yield return new WaitForSeconds(seconds);
            Debug.Log("...done shaking");
        }
    }
}
