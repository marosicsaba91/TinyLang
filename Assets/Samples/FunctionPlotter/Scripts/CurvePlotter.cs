using System.Diagnostics;
using Tiny.Runtime;
using UnityEngine;

namespace Tiny.Samples.FunctionPlotter
{
    /// <summary>
    /// Draws the curve of a TinyLang method with a LineRenderer. Every frame it calls the method once
    /// per sample, with t going from 0 to 1, so an edit to the code shows up on the next frame.
    /// The curve is drawn in this object's local space.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(LineRenderer))]
    public class CurvePlotter : MonoBehaviour
    {
        [Tooltip("Pick a preset to replace the code below with it.")]
        [SerializeField] CurvePreset preset = CurvePreset.Lissajous;
        [SerializeField, HideInInspector] CurvePreset appliedPreset = CurvePreset.Lissajous;

        [Tooltip("Maps t (0..1) to a point of the curve.")]
        public UniMethod<PlotLang, float, Vector3> curve = new() { Code = CurvePresets.Code(CurvePreset.Lissajous) };

        [Tooltip("How many times the method is called per frame.")]
        [Range(2, 5000)] public int sampleCount = 1000;

        LineRenderer line;
        Vector3[] points = new Vector3[0];
        float[] distances = new float[0];
        CompiledScript failedScript;
        readonly Stopwatch stopwatch = new();

        public CurvePreset Preset => preset;

        /// <summary>How many times the method ran in the last frame.</summary>
        public int CallsLastFrame { get; private set; }

        /// <summary>How long those calls took, in milliseconds.</summary>
        public float MsLastFrame { get; private set; }

        /// <summary>Why the curve wasn't redrawn this frame, or null when it was.</summary>
        public string Problem { get; private set; }

        /// <summary>The samples of the last frame, in local space.</summary>
        public Vector3[] Points => points;

        /// <summary>The length of the curve up to each sample.</summary>
        public float[] Distances => distances;

        public float Length => distances.Length > 0 ? distances[distances.Length - 1] : 0;

        /// <summary>Replaces the code with a preset's script.</summary>
        public void SetPreset(CurvePreset newPreset)
        {
            preset = newPreset;
            appliedPreset = newPreset;
            curve.Code = CurvePresets.Code(newPreset);
        }

        void OnValidate()
        {
            // Only a change of the dropdown replaces the code: editing the code keeps it.
            if (preset != appliedPreset) SetPreset(preset);
        }

        void Update()
        {
            Plot();
        }

        void Plot()
        {
            CallsLastFrame = 0;
            MsLastFrame = 0;
            Problem = null;

            // A compile error: keep the last curve. The Inspector shows the error under the code.
            CompiledScript script = curve.GetCompiled();
            if (script == null)
            {
                Problem = "compile error, see the Inspector";
                return;
            }

            // A runtime error stops the plotting until the code changes, so it is logged only once.
            if (script == failedScript)
            {
                Problem = "runtime error, see the Console";
                return;
            }

            // Paused in the Inspector (a breakpoint, or stepping): calling it here would restart that run.
            Execution lastRun = curve.LastRun;
            if (lastRun != null && lastRun.Status == ExecutionStatus.Running && lastRun.IsPaused)
            {
                Problem = "paused in the Inspector";
                return;
            }

            if (points.Length != sampleCount)
            {
                points = new Vector3[sampleCount];
                distances = new float[sampleCount];
            }

            stopwatch.Restart();
            for (int i = 0; i < sampleCount; i++)
            {
                float t = i / (sampleCount - 1f);
                Vector3 point = curve.Run(t, this);
                CallsLastFrame++;
                if (curve.LastRun.Status != ExecutionStatus.Finished)
                {
                    failedScript = script;
                    break;
                }
                points[i] = point;
            }
            stopwatch.Stop();
            MsLastFrame = (float)stopwatch.Elapsed.TotalMilliseconds;
            if (script == failedScript) return;

            distances[0] = 0;
            for (int i = 1; i < sampleCount; i++)
                distances[i] = distances[i - 1] + Vector3.Distance(points[i - 1], points[i]);

            if (line == null) line = GetComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.positionCount = sampleCount;
            line.SetPositions(points);
        }

        /// <summary>The point at a distance along the curve (local space), and the curve's direction there.</summary>
        public Vector3 PointAtDistance(float distance, out Vector3 tangent)
        {
            tangent = Vector3.forward;
            if (points.Length < 2) return points.Length == 1 ? points[0] : Vector3.zero;

            // Binary search for the segment that holds the distance.
            int low = 0;
            int high = distances.Length - 1;
            while (high - low > 1)
            {
                int mid = (low + high) / 2;
                if (distances[mid] <= distance) low = mid;
                else high = mid;
            }

            Vector3 from = points[low];
            Vector3 to = points[high];
            float segment = distances[high] - distances[low];
            float k = segment > 0 ? (distance - distances[low]) / segment : 0;
            if (segment > 0) tangent = (to - from) / segment;
            return Vector3.Lerp(from, to, k);
        }
    }
}
