using UnityEngine;

namespace Tiny.Samples.FunctionPlotter
{
    /// <summary>
    /// Moves along a <see cref="CurvePlotter"/>'s curve at a steady speed, using the samples the
    /// plotter computed this frame. It starts over at the beginning when it reaches the end.
    /// </summary>
    [DefaultExecutionOrder(100)] // after the plotter has sampled the curve
    public class CurveFollower : MonoBehaviour
    {
        public CurvePlotter plotter;

        [Tooltip("Units per second along the curve.")]
        [Range(0, 20)] public float speed = 4;

        [Tooltip("Turn to face the direction of the curve.")]
        public bool faceTangent = true;

        float distance;

        void Update()
        {
            if (plotter == null || plotter.Length <= 0) return;

            distance = Mathf.Repeat(distance + speed * Time.deltaTime, plotter.Length);
            Vector3 local = plotter.PointAtDistance(distance, out Vector3 tangent);

            Transform curveSpace = plotter.transform;
            transform.position = curveSpace.TransformPoint(local);
            if (faceTangent && tangent != Vector3.zero)
                transform.rotation = Quaternion.LookRotation(curveSpace.TransformDirection(tangent));
        }
    }
}
