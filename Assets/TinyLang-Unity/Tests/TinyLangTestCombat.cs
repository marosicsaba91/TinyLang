using System.Collections;
using UnityEngine;

namespace Tiny.Unity.Tests
{
    public interface IStats
    {
        float Attack { get; }
        float Armor { get; }
        void Push(Vector2 force);
    }

    public class TinyLangTestCombat : UniLang
    {
        protected override void Define(TinyLangBuilder b)
        {
            base.Define(b);

            b.AddInterface<IStats>();
            b.AddFunction("Attack", (IStats s) => s.Attack);
            b.AddFunction("Armor", (IStats s) => s.Armor);
            b.AddFunction("Push", (IStats s, Vector2 force) => s.Push(force));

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
