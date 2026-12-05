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
        /// * float, unary minus, == / != (Unity's, approximate), Normalized, MoveTowards and SmoothDamp. SmoothDamp(current, target, velocity,
        /// smoothTime) gives the next value and SmoothDampVelocity (same arguments) the next velocity, since
        /// scripts have no ref parameters. Scripts' vectors are Unity's own Vector2 / Vector3.
        /// </summary>
        public static TinyLangBuilder AddVectors(TinyLangBuilder b)
        {
            b.AddValueType<Vector2>()
                .Constructor((float x, float y) => new(x, y))
                .Text(v => "(" + ValueText.Float(v.x) + ", " + ValueText.Float(v.y) + ")");
            b.AddValueType<Vector3>()
                .Constructor((float x, float y, float z) => new(x, y, z))
                .Text(v => "(" + ValueText.Float(v.x) + ", " + ValueText.Float(v.y) + ", " + ValueText.Float(v.z) + ")");

            b.AddFunction("X", (Vector2 v) => v.x);
            b.AddFunction("Y", (Vector2 v) => v.y);
            b.AddOperator(BinaryOperator.Add, (Vector2 x, Vector2 y) => x + y);
            b.AddOperator(BinaryOperator.Subtract, (Vector2 x, Vector2 y) => x - y);
            b.AddOperator(BinaryOperator.Multiply, (Vector2 v, float f) => v * f);
            b.AddOperator(UnaryOperator.Negate, (Vector2 v) => -v);
            b.AddOperator(BinaryOperator.Equal, (Vector2 x, Vector2 y) => x == y);
            b.AddOperator(BinaryOperator.NotEqual, (Vector2 x, Vector2 y) => x != y);
            b.AddFunction("Normalized", (Vector2 v) => v.normalized);
            b.AddFunction("MoveTowards", (Vector2 current, Vector2 target, float maxDelta) => Vector2.MoveTowards(current, target, maxDelta));
            b.AddFunction("SmoothDamp", (Vector2 current, Vector2 target, Vector2 velocity, float smoothTime) =>
                Vector2.SmoothDamp(current, target, ref velocity, smoothTime));
            b.AddFunction("SmoothDampVelocity", (Vector2 current, Vector2 target, Vector2 velocity, float smoothTime) =>
            {
                Vector2.SmoothDamp(current, target, ref velocity, smoothTime);
                return velocity;
            });

            b.AddFunction("X", (Vector3 v) => v.x);
            b.AddFunction("Y", (Vector3 v) => v.y);
            b.AddFunction("Z", (Vector3 v) => v.z);
            b.AddOperator(BinaryOperator.Add, (Vector3 x, Vector3 y) => x + y);
            b.AddOperator(BinaryOperator.Subtract, (Vector3 x, Vector3 y) => x - y);
            b.AddOperator(BinaryOperator.Multiply, (Vector3 v, float f) => v * f);
            b.AddOperator(UnaryOperator.Negate, (Vector3 v) => -v);
            b.AddOperator(BinaryOperator.Equal, (Vector3 x, Vector3 y) => x == y);
            b.AddOperator(BinaryOperator.NotEqual, (Vector3 x, Vector3 y) => x != y);
            b.AddFunction("Normalized", (Vector3 v) => v.normalized);
            b.AddFunction("MoveTowards", (Vector3 current, Vector3 target, float maxDelta) => Vector3.MoveTowards(current, target, maxDelta));
            b.AddFunction("SmoothDamp", (Vector3 current, Vector3 target, Vector3 velocity, float smoothTime) =>
                Vector3.SmoothDamp(current, target, ref velocity, smoothTime));
            b.AddFunction("SmoothDampVelocity", (Vector3 current, Vector3 target, Vector3 velocity, float smoothTime) =>
            {
                Vector3.SmoothDamp(current, target, ref velocity, smoothTime);
                return velocity;
            });
            return b;
        }

        /// <summary>
        /// Color as a value type with its literals ((r, g, b), (r, g, b, a)), R, G, B, A, + (color),
        /// * float and Lerp(a, b, t). Scripts' colors are Unity's own Color.
        /// </summary>
        public static TinyLangBuilder AddColor(TinyLangBuilder b)
        {
            b.AddValueType<Color>()
                .Constructor((float r, float g, float blue) => new(r, g, blue))
                .Constructor((float r, float g, float blue, float a) => new(r, g, blue, a))
                .Text(c => "(" + ValueText.Float(c.r) + ", " + ValueText.Float(c.g) + ", " + ValueText.Float(c.b) + ", " + ValueText.Float(c.a) + ")");
            b.AddFunction("R", (Color c) => c.r);
            b.AddFunction("G", (Color c) => c.g);
            b.AddFunction("B", (Color c) => c.b);
            b.AddFunction("A", (Color c) => c.a);
            b.AddFunction("Lerp", (Color x, Color y, float t) => Color.LerpUnclamped(x, y, t));
            b.AddOperator(BinaryOperator.Add, (Color x, Color y) => x + y);
            b.AddOperator(BinaryOperator.Multiply, (Color c, float f) => c * f);
            return b;
        }

        /// <summary>
        /// Quaternion as a value type (identity by default, (x, y, z, w) literals), Euler, AngleAxis,
        /// LookRotation, Slerp, Inverse, Angle, EulerAngles, Quaternion * Quaternion and
        /// Quaternion * Vector3. Call AddVectors first.
        /// </summary>
        public static TinyLangBuilder AddQuaternion(TinyLangBuilder b)
        {
            b.AddValueType<Quaternion>()
                .Constructor((float x, float y, float z, float w) => new(x, y, z, w))
                .Text(q => "(" + ValueText.Float(q.x) + ", " + ValueText.Float(q.y) + ", " + ValueText.Float(q.z) + ", " + ValueText.Float(q.w) + ")")
                .Type.DefaultValue = Quaternion.identity;
            b.AddFunction("Euler", (Vector3 euler) => Quaternion.Euler(euler));
            b.AddFunction("AngleAxis", (float degrees, Vector3 axis) => Quaternion.AngleAxis(degrees, axis));
            b.AddFunction("LookRotation", (Vector3 forward) => Quaternion.LookRotation(forward));
            b.AddFunction("LookRotation", (Vector3 forward, Vector3 up) => Quaternion.LookRotation(forward, up));
            b.AddFunction("Slerp", (Quaternion x, Quaternion y, float t) => Quaternion.SlerpUnclamped(x, y, t));
            b.AddFunction("Inverse", (Quaternion q) => Quaternion.Inverse(q));
            b.AddFunction("Angle", (Quaternion x, Quaternion y) => Quaternion.Angle(x, y));
            b.AddFunction("EulerAngles", (Quaternion q) => q.eulerAngles);
            b.AddOperator(BinaryOperator.Multiply, (Quaternion x, Quaternion y) => x * y);
            b.AddOperator(BinaryOperator.Multiply, (Quaternion q, Vector3 v) => q * v);
            return b;
        }

        /// <summary>
        /// Transform as an object type (usable with @Ref), with Position, LocalPosition, Rotation,
        /// LocalRotation, EulerAngles, Scale (local) and their setters (SetPosition...), Forward, Right, Up,
        /// Translate and Rotate (in the transform's own space, like Unity's) and LookAt (a point or a
        /// Transform). Call AddVectors and AddQuaternion first.
        /// </summary>
        public static TinyLangBuilder AddTransform(TinyLangBuilder b)
        {
            b.AddClass<Transform>();
            b.AddFunction("Position", (Transform t) => t.position);
            b.AddFunction("SetPosition", (Transform t, Vector3 v) => { t.position = v; });
            b.AddFunction("LocalPosition", (Transform t) => t.localPosition);
            b.AddFunction("SetLocalPosition", (Transform t, Vector3 v) => { t.localPosition = v; });
            b.AddFunction("Rotation", (Transform t) => t.rotation);
            b.AddFunction("SetRotation", (Transform t, Quaternion q) => { t.rotation = q; });
            b.AddFunction("LocalRotation", (Transform t) => t.localRotation);
            b.AddFunction("SetLocalRotation", (Transform t, Quaternion q) => { t.localRotation = q; });
            b.AddFunction("EulerAngles", (Transform t) => t.eulerAngles);
            b.AddFunction("SetEulerAngles", (Transform t, Vector3 v) => { t.eulerAngles = v; });
            b.AddFunction("Scale", (Transform t) => t.localScale);
            b.AddFunction("SetScale", (Transform t, Vector3 v) => { t.localScale = v; });
            b.AddFunction("Forward", (Transform t) => t.forward);
            b.AddFunction("Right", (Transform t) => t.right);
            b.AddFunction("Up", (Transform t) => t.up);
            b.AddFunction("Translate", (Transform t, Vector3 v) => t.Translate(v));
            b.AddFunction("Rotate", (Transform t, Vector3 euler) => t.Rotate(euler));
            b.AddFunction("LookAt", (Transform t, Vector3 point) => t.LookAt(point));
            b.AddFunction("LookAt", (Transform t, Transform target) => t.LookAt(target));
            return b;
        }

        /// <summary>
        /// Camera as an object type (usable with @Ref), the global mainCamera (Camera.main), FieldOfView,
        /// OrthographicSize, BackgroundColor and their setters, and the point conversions ScreenToWorldPoint,
        /// WorldToScreenPoint, ViewportToWorldPoint and WorldToViewportPoint. Call AddVectors and AddColor first.
        /// </summary>
        public static TinyLangBuilder AddCamera(TinyLangBuilder b)
        {
            b.AddClass<Camera>();
            b.AddGlobal("mainCamera", () => Camera.main);
            b.AddFunction("FieldOfView", (Camera c) => c.fieldOfView);
            b.AddFunction("SetFieldOfView", (Camera c, float degrees) => { c.fieldOfView = degrees; });
            b.AddFunction("OrthographicSize", (Camera c) => c.orthographicSize);
            b.AddFunction("SetOrthographicSize", (Camera c, float size) => { c.orthographicSize = size; });
            b.AddFunction("BackgroundColor", (Camera c) => c.backgroundColor);
            b.AddFunction("SetBackgroundColor", (Camera c, Color color) => { c.backgroundColor = color; });
            b.AddFunction("ScreenToWorldPoint", (Camera c, Vector3 p) => c.ScreenToWorldPoint(p));
            b.AddFunction("WorldToScreenPoint", (Camera c, Vector3 p) => c.WorldToScreenPoint(p));
            b.AddFunction("ViewportToWorldPoint", (Camera c, Vector3 p) => c.ViewportToWorldPoint(p));
            b.AddFunction("WorldToViewportPoint", (Camera c, Vector3 p) => c.WorldToViewportPoint(p));
            return b;
        }

        /// <summary>
        /// Random(min, max) from UnityEngine.Random.Range: for floats max is inclusive, for ints exclusive.
        /// </summary>
        public static TinyLangBuilder AddRandom(TinyLangBuilder b)
        {
            b.AddFunction("Random", (float min, float max) => Random.Range(min, max));
            b.AddFunction("Random", (int min, int max) => Random.Range(min, max));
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
