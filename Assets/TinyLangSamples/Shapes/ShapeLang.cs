using Tiny.Compiler;
using UnityEngine;

namespace Tiny.Samples
{
    /// <summary>A small math language for curves and motion: trigonometry and vector arithmetic.</summary>
    public class ShapeLang : TinyLang
    {
        protected override void Define(TinyLangBuilder b)
        {
            b.UseStandardLibrary(); // Min Max Clamp Abs Round Select

            b.AddFunction("Sin", (float x) => Mathf.Sin(x));
            b.AddFunction("Cos", (float x) => Mathf.Cos(x));
            b.AddFunction("Tan", (float x) => Mathf.Tan(x));
            b.AddFunction("Sqrt", (float x) => Mathf.Sqrt(x));
            b.AddFunction("Pow", (float x, float p) => Mathf.Pow(x, p));
            b.AddFunction("Lerp", (float a, float c, float t) => Mathf.Lerp(a, c, t));
            b.AddFunction("PingPong", (float t, float length) => Mathf.PingPong(t, length));
            b.AddFunction("Noise", (float x, float y) => Mathf.PerlinNoise(x, y));
            b.AddGlobal("PI", () => Mathf.PI);
            b.AddGlobal("time", () => Time.time);

            b.AddFunction("X", (Vector3 v) => v.x);
            b.AddFunction("Y", (Vector3 v) => v.y);
            b.AddFunction("Z", (Vector3 v) => v.z);
            b.AddFunction("Length", (Vector3 v) => v.magnitude);
            b.AddOperator(BinaryOperator.Add, (Vector3 a, Vector3 c) => a + c);
            b.AddOperator(BinaryOperator.Subtract, (Vector3 a, Vector3 c) => a - c);
            b.AddOperator(BinaryOperator.Multiply, (Vector3 v, float f) => v * f);
            b.AddOperator(BinaryOperator.Multiply, (float f, Vector3 v) => f * v);
            b.AddOperator(BinaryOperator.Divide, (Vector3 v, float f) => v / f);
            b.AddOperator(UnaryOperator.Negate, (Vector3 v) => -v);
        }
    }
}
