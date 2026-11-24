using UnityEngine;
using None = System.ValueTuple;

namespace Tiny.Samples
{
    /// <summary>
    /// Try TinyLang in the Inspector: add this component to a GameObject, drop a Stats asset into the
    /// @UniRef fields, then press ▶ or ⏭ on a field. Use the component's ⋮ menu to call the
    /// methods from C# ("Hit from the right").
    /// </summary>
    public class EnemyCombat : MonoBehaviour
    {
        // Two inputs, one output. A single output has no tuple name, so the row is named here.
        [TinyRowNames(Out = new[] { "damage" })]
        public TinyMethod<CombatLang, (Vector2 hitDir, bool isCrit), float> damageFormula = new TinyMethod<CombatLang, (Vector2 hitDir, bool isCrit), float>
        {
            Code = "IStats stats = @UniRef\n" +
                   "float atk = Attack(stats) * 1.5\n" +
                   "float crit = 2.5\n" +
                   "float armor = Armor(stats)\n" +
                   "float m = Select(isCrit, crit, 1)\n" +
                   "damage = Max(0, atk * m - armor)\n" +
                   "Push(stats, hitDir * damage)",
        };

        // One value in, one value out: rows in1 / out1 (rename them in the Inspector).
        public TinyMethod<CombatLang, int, bool> isEven = new TinyMethod<CombatLang, int, bool>
        {
            Code = "out1 = in1 % 2 == 0",
        };

        // Several values out, none in.
        public TinyMethod<CombatLang, None, (string label, int total)> sumUp = new TinyMethod<CombatLang, None, (string label, int total)>
        {
            Code = "for (int i = 1; i <= 10; i += 1) {\n" +
                   "    total += i\n" +
                   "}\n" +
                   "label = \"Sum at \" + Round(time, 1) + \" s\"",
        };

        // An action: values in, nothing out.
        public TinyMethod<CombatLang, (string name, int count), None> log = new TinyMethod<CombatLang, (string name, int count), None>
        {
            Code = "Log(name, count)",
        };

        [ContextMenu("Hit from the right")]
        void HitFromTheRight()
        {
            float damage = damageFormula.Run((Vector2.right, false), this);
            Debug.Log($"damageFormula returned {damage}", this);
        }

        [ContextMenu("Is 4 even?")]
        void IsFourEven() => Debug.Log($"isEven(4) = {isEven.Run(4, this)}", this);

        [ContextMenu("Sum up")]
        void SumUp()
        {
            var (label, total) = sumUp.Run(default, this);
            Debug.Log($"{label}: {total}", this);
        }
    }
}
