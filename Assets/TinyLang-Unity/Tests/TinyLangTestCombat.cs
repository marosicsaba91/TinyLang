using System.Collections;
using UnityEngine;

namespace Tiny.Unity.Tests
{
    /// <summary>Something that can be hit. Scripts only see it as a handle passed to the functions below.</summary>
    public interface IStats
    {
        float Attack { get; }
        float Armor { get; }
        void Push(Vector2 force);
    }

    /// <summary>The combat language the Unity-layer tests run on: UniLang plus IStats and a blocking C# coroutine (the CombatLang of the design doc, section 2).</summary>
    public class TinyLangTestCombat : UniLang
    {
        protected override void Define(TinyLangBuilder b)
        {
            base.Define(b); // UniLang: the standard TinyLang, vector math, Debug.Log, time

            b.AddInterface<IStats>();
            b.AddFunction("Attack", (IStats s) => s.Attack);
            b.AddFunction("Armor", (IStats s) => s.Armor);
            b.AddFunction("Push", (IStats s, Vector2 force) => s.Push(force));

            // A blocking C# coroutine that yields a Unity WaitForSeconds.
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
