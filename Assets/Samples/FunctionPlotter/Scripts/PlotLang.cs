using UnityEngine;

namespace Tiny.Samples.FunctionPlotter
{
    /// <summary>
    /// The Function Plotter's language: only curve math, Vector3 literals and time. It doesn't call
    /// base.Define, so scripts don't see UniLang's other functions (Log, Min, Max, Round...): the
    /// whole language is the list below. It still is a UniLang, so Vector3 values convert to and from
    /// Unity's Vector3.
    /// </summary>
    public class PlotLang : UniLang
    {
        protected override void Define(TinyLangBuilder b)
        {
            // Vector3 literals: point = (x, y, z). Vector2 comes along with them.
            b.UseVectors<Vector2, Vector3>();

            b.AddFunction("Sin", (float x) => Mathf.Sin(x));
            b.AddFunction("Cos", (float x) => Mathf.Cos(x));
            b.AddFunction("Tan", (float x) => Mathf.Tan(x));
            b.AddFunction("Abs", (float x) => Mathf.Abs(x));
            b.AddFunction("Pow", (float x, float power) => Mathf.Pow(x, power));
            b.AddFunction("Sqrt", (float x) => Mathf.Sqrt(x));
            b.AddFunction("Lerp", (float start, float end, float t) => Mathf.LerpUnclamped(start, end, t));
            b.AddFunction("Clamp", (float x, float min, float max) => Mathf.Clamp(x, min, max));

            b.AddGlobal("PI", () => Mathf.PI);
            b.AddGlobal("time", () => Time.time);
        }
    }
}
