using UnityEngine;

namespace Tiny.Unity.Tests
{
    /// <summary>A UnityEngine.Object IStats for the tests (made with ScriptableObject.CreateInstance).</summary>
    public class TestStats : ScriptableObject, IStats
    {
        public float attack;
        public float armor;

        public float Attack => attack;
        public float Armor => armor;
        public void Push(Vector2 force) { }
    }
}
