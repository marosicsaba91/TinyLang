using UnityEngine;

namespace Tiny.Samples
{
    /// <summary>
    /// Moves its GameObject along a TinyLang function of time: position(t), in local space around where it
    /// started. Enter Play mode, then edit the code (pause the run in the Inspector to step through it).
    /// </summary>
    public class TinyMover : MonoBehaviour
    {
        [Tooltip("Multiplies time before it goes into the function.")]
        public float speed = 1;

        [TinyRowNames(In = new[] { "t" }, Out = new[] { "position" })]
        public TinyMethod<ShapeLang, float, Vector3> path = new TinyMethod<ShapeLang, float, Vector3>
        {
            Code = "// A figure eight that bobs up and down\n" +
                   "float x = Sin(t) * 3\n" +
                   "float z = Sin(t * 2) * 1.5\n" +
                   "float y = 0.5 + Abs(Sin(t * 4)) * 0.5\n" +
                   "position = (x, y, z)",
        };

        Vector3 _origin;

        void Awake()
        {
            TinyScriptField.SyncRows(this);
            _origin = transform.localPosition;
        }

        void OnValidate() => TinyScriptField.SyncRows(this);

        void Update()
        {
            // TryRun doesn't log: while the code is broken the last version that compiled keeps moving it.
            if (path.TryRun(Time.time * speed, out Vector3 p)) transform.localPosition = _origin + p;
        }
    }
}
