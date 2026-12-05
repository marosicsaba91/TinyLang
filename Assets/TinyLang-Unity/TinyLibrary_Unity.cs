using Tiny.Compiler;
using Tiny.Runtime;
using UnityEngine;

namespace Tiny
{
    /// <summary>
    /// Opt-in Unity function sets for a <see cref="TinyLang"/>, next to the engine-free
    /// <see cref="TinyLibrary"/>. Call them from Define: <c>TinyLibrary_Unity.AddVectors(b);</c>.
    /// Vectors need a language that converts Unity vectors (such as <see cref="UniLang"/> and the
    /// languages derived from it).
    /// </summary>
    public static class TinyLibrary_Unity
    {
        /// <summary>
        /// Vector2 / Vector3 as value types with their literals ((1, 2), (1, 2, 3)), X, Y, Z, + - (vector),
        /// * float and unary minus. Scripts' vectors are Unity's own Vector2 / Vector3.
        /// </summary>
        public static TinyLangBuilder AddVectors(TinyLangBuilder b)
        {
            b.AddValueType<Vector2>()
                .Constructor((float x, float y) => new Vector2(x, y))
                .Text(v => "(" + ValueText.Float(v.x) + ", " + ValueText.Float(v.y) + ")");
            b.AddValueType<Vector3>()
                .Constructor((float x, float y, float z) => new Vector3(x, y, z))
                .Text(v => "(" + ValueText.Float(v.x) + ", " + ValueText.Float(v.y) + ", " + ValueText.Float(v.z) + ")");

            b.AddFunction("X", (Vector2 v) => v.x);
            b.AddFunction("Y", (Vector2 v) => v.y);
            b.AddOperator(BinaryOperator.Add, (Vector2 x, Vector2 y) => x + y);
            b.AddOperator(BinaryOperator.Subtract, (Vector2 x, Vector2 y) => x - y);
            b.AddOperator(BinaryOperator.Multiply, (Vector2 v, float f) => v * f);
            b.AddOperator(UnaryOperator.Negate, (Vector2 v) => -v);

            b.AddFunction("X", (Vector3 v) => v.x);
            b.AddFunction("Y", (Vector3 v) => v.y);
            b.AddFunction("Z", (Vector3 v) => v.z);
            b.AddOperator(BinaryOperator.Add, (Vector3 x, Vector3 y) => x + y);
            b.AddOperator(BinaryOperator.Subtract, (Vector3 x, Vector3 y) => x - y);
            b.AddOperator(BinaryOperator.Multiply, (Vector3 v, float f) => v * f);
            b.AddOperator(UnaryOperator.Negate, (Vector3 v) => -v);
            return b;
        }

        /// <summary>
        /// The read-only globals time, deltaTime, fixedDeltaTime and unscaledDeltaTime (Unity's Time.time,
        /// Time.deltaTime...), read again on every use.
        /// </summary>
        public static TinyLangBuilder AddUnityTime(TinyLangBuilder b)
        {
            b.AddGlobal("time", () => Time.time);
            b.AddGlobal("deltaTime", () => Time.deltaTime);
            b.AddGlobal("fixedDeltaTime", () => Time.fixedDeltaTime);
            b.AddGlobal("unscaledDeltaTime", () => Time.unscaledDeltaTime);
            return b;
        }

        /// <summary>
        /// Log, Warning and Error, each as (text) and (text, value), to the Unity console
        /// (Debug.Log, Debug.LogWarning, Debug.LogError).
        /// </summary>
        public static TinyLangBuilder AddLogging(TinyLangBuilder b)
        {
            b.AddFunction("Log", (string text) => Debug.Log(text));
            b.AddFunction("Log", (string text, float value) => Debug.Log(WithValue(text, value)));
            b.AddFunction("Warning", (string text) => Debug.LogWarning(text));
            b.AddFunction("Warning", (string text, float value) => Debug.LogWarning(WithValue(text, value)));
            b.AddFunction("Error", (string text) => Debug.LogError(text));
            b.AddFunction("Error", (string text, float value) => Debug.LogError(WithValue(text, value)));
            return b;
        }

        static string WithValue(string text, float value) => text + " " + ValueText.Float(value);
    }
}
