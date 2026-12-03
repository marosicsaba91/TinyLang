using UnityEngine;

namespace Tiny.Samples
{
    /// <summary>
    /// A LineRenderer whose shape is a TinyLang function: point(t) for t from 0 to 1. Edit the code in
    /// the Inspector and the line follows as you type (in Edit mode too); with "time" in the code it moves.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(LineRenderer))]
    public class TinyCurve : MonoBehaviour
    {
        [Range(2, 2000)] public int points = 200;

        [TinyRowNames(In = new[] { "t" }, Out = new[] { "point" })]
        public TinyMethod<ShapeLang, float, Vector3> shape = new TinyMethod<ShapeLang, float, Vector3>
        {
            Code = "// A spiral: t goes from 0 to 1\n" +
                   "float turns = 3\n" +
                   "float a = t * 2 * PI * turns\n" +
                   "float r = 0.5 + t * 2\n" +
                   "point = (Cos(a) * r, Sin(a) * r, 0)",
        };

        LineRenderer _line;
        Vector3[] _buffer;

        void OnEnable()
        {
            _line = GetComponent<LineRenderer>();
            _line.useWorldSpace = false;
            if (_line.sharedMaterial == null)
            {
                Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
                if (shader != null) _line.sharedMaterial = new Material(shader) { hideFlags = HideFlags.DontSave, color = new Color(0.4f, 0.9f, 1f) };
            }
            if (_line.widthMultiplier >= 1f) _line.widthMultiplier = 0.05f;
            TinyScriptField.SyncRows(this);
            Rebuild();
        }

        void OnValidate()
        {
            TinyScriptField.SyncRows(this);
#if UNITY_EDITOR
            // Redraw right after an Inspector edit (in Edit mode Update only runs when something changes).
            UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
#endif
        }

        void Update() => Rebuild();

        /// <summary>Samples the TinyLang function. Keeps the last good line while the code doesn't run.</summary>
        public void Rebuild()
        {
            if (_line == null) return;
            int n = Mathf.Max(2, points);
            if (_buffer == null || _buffer.Length != n) _buffer = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                if (!shape.TryRun(i / (float)(n - 1), out Vector3 p)) return;
                _buffer[i] = p;
            }
            _line.positionCount = n;
            _line.SetPositions(_buffer);
        }
    }
}
