using UnityEngine;

namespace Tiny.Samples
{
    /// <summary>An IStats that lives in the project, to drop into @UniRef fields.</summary>
    [CreateAssetMenu(menuName = "TinyLang Samples/Stats", fileName = "Stats")]
    public class StatsAsset : ScriptableObject, IStats
    {
        [SerializeField] float attack = 40;
        [SerializeField] float armor = 8;

        public float Attack => attack;
        public float Armor => armor;
        public void Push(Vector2 force) => Debug.Log($"{name} pushed by {force}");
    }
}
