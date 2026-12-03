using UnityEngine;
using None = System.ValueTuple;

namespace Tiny.Samples
{
    /// <summary>
    /// Try TinyLang in the Inspector: add this component to a GameObject, then press ▶ or ⏭ on a
    /// field. Every field uses UniLang: the standard TinyLang plus Vector2 / Vector3, Debug.Log and time. Use the component's ⋮ menu to call
    /// the methods from C# ("Hit (attack 40, armor 8)").
    /// </summary>
    public class TinySamples : MonoBehaviour
    {
        // Three inputs, one output. A single output's row is named "result" (rename it in the Inspector).
        public UniMethod<UniLang, (float attack, float armor, bool isCrit), float> damageFormula = new()
        {
            Code = "float m = Select(isCrit, 2.5, 1)\n" +
                   "result = Max(0, attack * 1.5 * m - armor)",
        };

        // One value in, one value out: rows input / result (rename them in the Inspector).
        public UniMethod<UniLang, int, bool> isEven = new()
        {
            Code = "result = input % 2 == 0",
        };

        // Several values out, none in.
        public UniMethod<UniLang, None, (string label, int total)> sumUp = new()
        {
            Code = "for (int i = 1; i <= 10; i += 1) {\n" +
                   "    total += i\n" +
                   "}\n" +
                   "label = \"Sum at \" + Round(time, 1) + \" s\"",
        };

        // An action: values in, nothing out.
        public UniMethod<UniLang, (string name, int count), None> log = new()
        {
            Code = "Log(name, count)",
        };

        // A coroutine: it waits, and can be paused and stepped in the Inspector (try ▶ and ▶| here).
        public UniCoroutine<UniLang, int, None> taunt = new()
        {
            Code = "for (int i = input; i > 0; i -= 1) {\n" +
                   "    Log(\"Attack in \" + i)\n" +
                   "    WaitSeconds(1)\n" +
                   "}\n" +
                   "Log(\"Attack!\")",
        };

        // Parallel tasks: a pulse that runs until stopped, and two tasks joined with WaitAll.
        public UniCoroutine<UniLang, None, None> forkDemo = new()
        {
            Code = "task pulse = fork {\n" +
                   "    while (true) {\n" +
                   "        Log(\"pulse\")\n" +
                   "        WaitSeconds(0.5)\n" +
                   "    }\n" +
                   "}\n" +
                   "task wave = fork {\n" +
                   "    Log(\"wave starts\")\n" +
                   "    WaitSeconds(1)\n" +
                   "}\n" +
                   "task timer = fork WaitSeconds(2)\n" +
                   "WaitAll(wave, timer)\n" +
                   "Stop(pulse)\n" +
                   "Log(\"done: \" + pulse)",
        };

        [ContextMenu("Hit (attack 40, armor 8)")]
        void Hit()
        {
            float damage = damageFormula.Run((40, 8, false), this);
            Debug.Log($"damageFormula returned {damage}", this);
        }

        [ContextMenu("Is 4 even?")]
        void IsFourEven() => Debug.Log($"isEven(4) = {isEven.Run(4, this)}", this);

        [ContextMenu("Start taunt (Play mode)")]
        void StartTaunt() => taunt.Run(3, this);

        [ContextMenu("Sum up")]
        void SumUp()
        {
            var (label, total) = sumUp.Run(default, this);
            Debug.Log($"{label}: {total}", this);
        }
    }
}
