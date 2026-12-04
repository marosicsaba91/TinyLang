using UnityEngine;
using None = System.ValueTuple;

namespace Tiny.Samples
{
    /// <summary>
    /// Try TinyLang in the Inspector: add this component to a GameObject, then press ▶ or ⏭ on a
    /// field. Every field uses UniLang: the standard TinyLang plus Vector2 / Vector3, Debug.Log and time. Use the component's ⋮ menu to call
    /// the methods from C# ("Hit (attack 40, armor 8)"). The [In] / [Out] rows are lines of the code: they
    /// may stand anywhere, the [In] rows in the order of the C# inputs and the [Out] rows in the order of the outputs.
    /// </summary>
    public class TinySamples : MonoBehaviour
    {
        // Three inputs, one output.
        public UniMethod<UniLang, (float attack, float armor, bool isCrit), float> damageFormula = new()
        {
            Code = "[In] float attack = 0\n" +
                   "[In] float armor = 0\n" +
                   "[In] bool isCrit = false\n" +
                   "[Out] float result = 0\n" +
                   "float m = Select(isCrit, 2.5, 1)\n" +
                   "result = Max(0, attack * 1.5 * m - armor)",
        };

        // One value in, one value out.
        public UniMethod<UniLang, int, bool> isEven = new()
        {
            Code = "[In] int input = 0\n" +
                   "[Out] bool result = false\n" +
                   "result = input % 2 == 0",
        };

        // Several values out, none in.
        public UniMethod<UniLang, None, (string label, int total)> sumUp = new()
        {
            Code = "[Out] string label = \"\"\n" +
                   "[Out] int total = 0\n" +
                   "for (int i = 1; i <= 10; i++)\n" +
                   "\ttotal += i\n" +
                   "label = \"Sum at \" + Round(time, 1) + \" s\"",
        };

        // An action: values in, nothing out.
        public UniMethod<UniLang, (string name, int count), None> log = new()
        {
            Code = "[In] string name = \"\"\n" +
                   "[In] int count = 0\n" +
                   "Log(name, count)",
        };

        // A coroutine: it waits, and can be paused and stepped in the Inspector (try ▶ and ▶| here).
        public UniCoroutine<UniLang, int, None> taunt = new()
        {
            Code = "[In] int input = 0\n" +
                   "for (int i = input; i > 0; i--)\n" +
                   "\tLog(\"Attack in \" + i)\n" +
                   "\tWaitSeconds(1)\n" +
                   "Log(\"Attack!\")",
        };

        // Parallel tasks: a pulse that runs until stopped, and two tasks joined with WaitAll.
        public UniCoroutine<UniLang, None, None> forkDemo = new()
        {
            Code = "task pulse = fork\n" +
                   "\twhile (true)\n" +
                   "\t\tLog(\"pulse\")\n" +
                   "\t\tWaitSeconds(0.5)\n" +
                   "task wave = fork\n" +
                   "\tLog(\"wave starts\")\n" +
                   "\tWaitSeconds(1)\n" +
                   "task timer = fork\n\tWaitSeconds(2)\n" +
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
