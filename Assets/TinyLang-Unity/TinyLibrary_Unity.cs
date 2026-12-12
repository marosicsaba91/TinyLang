using System.Threading;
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
        /// Vector2 / Vector3 as value types with their literals ((1, 2), (1, 2, 3)), the properties x, y, z
        /// (settable), Normalized and Magnitude, + - (vector), * float, unary minus, Distance, MoveTowards and SmoothDamp,
        /// and the explicit casts (Vector2) v3 (drops z) and (Vector3) v2 (z = 0). SmoothDamp(current, target, velocity,
        /// smoothTime) gives the next value and SmoothDampVelocity (same arguments) the next velocity, since
        /// scripts have no ref parameters. Scripts' vectors are Unity's own Vector2 / Vector3.
        /// </summary>
        public static TinyLangBuilder AddVectors(TinyLangBuilder b)
        {
            b.AddValueType<Vector2>()
                .Constructor((float x, float y) => new Vector2(x, y))
                .Text(v => "(" + ValueText.Float(v.x) + ", " + ValueText.Float(v.y) + ")");
            b.AddValueType<Vector3>()
                .Constructor((float x, float y, float z) => new Vector3(x, y, z))
                .Text(v => "(" + ValueText.Float(v.x) + ", " + ValueText.Float(v.y) + ", " + ValueText.Float(v.z) + ")");

            b.AddProperty("x", v => v.x, (Vector2 v, float x) => { v.x = x; return v; });
            b.AddProperty("y", v => v.y, (Vector2 v, float y) => { v.y = y; return v; });
            b.AddOperator(BinaryOperator.Add, (Vector2 x, Vector2 y) => x + y);
            b.AddOperator(BinaryOperator.Subtract, (Vector2 x, Vector2 y) => x - y);
            b.AddOperator(BinaryOperator.Multiply, (Vector2 v, float f) => v * f);
            b.AddOperator(UnaryOperator.Negate, (Vector2 v) => -v);
            b.AddProperty("Normalized", (Vector2 v) => v.normalized);
            b.AddProperty("Magnitude", (Vector2 v) => v.magnitude);
            b.AddFunction("Distance", (Vector2 x, Vector2 y) => Vector2.Distance(x, y));
            b.AddFunction("MoveTowards", (Vector2 current, Vector2 target, float maxDelta) => Vector2.MoveTowards(current, target, maxDelta));
            b.AddFunction("SmoothDamp", (Vector2 current, Vector2 target, Vector2 velocity, float smoothTime) =>
                Vector2.SmoothDamp(current, target, ref velocity, smoothTime));
            b.AddFunction("SmoothDampVelocity", (Vector2 current, Vector2 target, Vector2 velocity, float smoothTime) =>
            {
                Vector2.SmoothDamp(current, target, ref velocity, smoothTime);
                return velocity;
            });

            b.AddProperty("x", v => v.x, (Vector3 v, float x) => { v.x = x; return v; });
            b.AddProperty("y", v => v.y, (Vector3 v, float y) => { v.y = y; return v; });
            b.AddProperty("z", v => v.z, (Vector3 v, float z) => { v.z = z; return v; });
            b.AddOperator(BinaryOperator.Add, (Vector3 x, Vector3 y) => x + y);
            b.AddOperator(BinaryOperator.Subtract, (Vector3 x, Vector3 y) => x - y);
            b.AddOperator(BinaryOperator.Multiply, (Vector3 v, float f) => v * f);
            b.AddOperator(UnaryOperator.Negate, (Vector3 v) => -v);
            b.AddProperty("Normalized", (Vector3 v) => v.normalized);
            b.AddProperty("Magnitude", (Vector3 v) => v.magnitude);
            b.AddFunction("Distance", (Vector3 x, Vector3 y) => Vector3.Distance(x, y));
            b.AddFunction("MoveTowards", (Vector3 current, Vector3 target, float maxDelta) => Vector3.MoveTowards(current, target, maxDelta));
            b.AddFunction("SmoothDamp", (Vector3 current, Vector3 target, Vector3 velocity, float smoothTime) =>
                Vector3.SmoothDamp(current, target, ref velocity, smoothTime));
            b.AddFunction("SmoothDampVelocity", (Vector3 current, Vector3 target, Vector3 velocity, float smoothTime) =>
            {
                Vector3.SmoothDamp(current, target, ref velocity, smoothTime);
                return velocity;
            });

            b.AddCast((Vector3 v) => new Vector2(v.x, v.y));
            b.AddCast((Vector2 v) => new Vector3(v.x, v.y, 0));
            return b;
        }

        /// <summary>
        /// Vector2Int / Vector3Int with int literals ((1, 2), (1, 2, 3)), the settable int x, y, z, + - (vector),
        /// * int, unary minus, Magnitude, Distance, Min and Max (per component). They convert implicitly to
        /// Vector2 / Vector3; the other way is (Vector2Int) v (truncates) or Round(v), Floor(v), Ceil(v).
        /// (Vector2Int) and (Vector3Int) convert between the two (z drops / is 0). Call AddVectors first.
        /// </summary>
        public static TinyLangBuilder AddIntVectors(TinyLangBuilder b)
        {
            b.AddValueType<Vector2Int>()
                .Constructor((int x, int y) => new Vector2Int(x, y))
                .Text(v => "(" + v.x + ", " + v.y + ")");
            b.AddValueType<Vector3Int>()
                .Constructor((int x, int y, int z) => new Vector3Int(x, y, z))
                .Text(v => "(" + v.x + ", " + v.y + ", " + v.z + ")");

            b.AddProperty("x", v => v.x, (Vector2Int v, int x) => { v.x = x; return v; });
            b.AddProperty("y", v => v.y, (Vector2Int v, int y) => { v.y = y; return v; });
            b.AddOperator(BinaryOperator.Add, (Vector2Int x, Vector2Int y) => x + y);
            b.AddOperator(BinaryOperator.Subtract, (Vector2Int x, Vector2Int y) => x - y);
            b.AddOperator(BinaryOperator.Multiply, (Vector2Int v, int i) => v * i);
            b.AddOperator(UnaryOperator.Negate, (Vector2Int v) => -v);
            b.AddProperty("Magnitude", (Vector2Int v) => v.magnitude);
            b.AddFunction("Distance", (Vector2Int x, Vector2Int y) => Vector2Int.Distance(x, y));
            b.AddFunction("Min", (Vector2Int x, Vector2Int y) => Vector2Int.Min(x, y));
            b.AddFunction("Max", (Vector2Int x, Vector2Int y) => Vector2Int.Max(x, y));
            b.AddFunction("Round", (Vector2 v) => new Vector2Int(Round(v.x), Round(v.y)));
            b.AddFunction("Floor", (Vector2 v) => Vector2Int.FloorToInt(v));
            b.AddFunction("Ceil", (Vector2 v) => Vector2Int.CeilToInt(v));
            b.AddCast((Vector2Int v) => (Vector2)v, isImplicit: true);
            b.AddCast((Vector2 v) => new Vector2Int((int)v.x, (int)v.y));

            b.AddProperty("x", v => v.x, (Vector3Int v, int x) => { v.x = x; return v; });
            b.AddProperty("y", v => v.y, (Vector3Int v, int y) => { v.y = y; return v; });
            b.AddProperty("z", v => v.z, (Vector3Int v, int z) => { v.z = z; return v; });
            b.AddOperator(BinaryOperator.Add, (Vector3Int x, Vector3Int y) => x + y);
            b.AddOperator(BinaryOperator.Subtract, (Vector3Int x, Vector3Int y) => x - y);
            b.AddOperator(BinaryOperator.Multiply, (Vector3Int v, int i) => v * i);
            b.AddOperator(UnaryOperator.Negate, (Vector3Int v) => -v);
            b.AddProperty("Magnitude", (Vector3Int v) => v.magnitude);
            b.AddFunction("Distance", (Vector3Int x, Vector3Int y) => Vector3Int.Distance(x, y));
            b.AddFunction("Min", (Vector3Int x, Vector3Int y) => Vector3Int.Min(x, y));
            b.AddFunction("Max", (Vector3Int x, Vector3Int y) => Vector3Int.Max(x, y));
            b.AddFunction("Round", (Vector3 v) => new Vector3Int(Round(v.x), Round(v.y), Round(v.z)));
            b.AddFunction("Floor", (Vector3 v) => Vector3Int.FloorToInt(v));
            b.AddFunction("Ceil", (Vector3 v) => Vector3Int.CeilToInt(v));
            b.AddCast((Vector3Int v) => (Vector3)v, isImplicit: true);
            b.AddCast((Vector3 v) => new Vector3Int((int)v.x, (int)v.y, (int)v.z));

            b.AddCast((Vector3Int v) => new Vector2Int(v.x, v.y));
            b.AddCast((Vector2Int v) => new Vector3Int(v.x, v.y, 0));
            return b;
        }

        /// <summary>Half away from zero, like TinyLibrary's Round (Unity's RoundToInt rounds half to even).</summary>
        static int Round(float x) => (int)System.Math.Round(x, System.MidpointRounding.AwayFromZero);

        /// <summary>
        /// Color as a value type with its literals ((r, g, b), (r, g, b, a)), the settable r, g, b, a, + (color),
        /// * float and Lerp(a, b, t). Scripts' colors are Unity's own Color.
        /// </summary>
        public static TinyLangBuilder AddColor(TinyLangBuilder b)
        {
            b.AddValueType<Color>()
                .Constructor((float r, float g, float blue) => new Color(r, g, blue))
                .Constructor((float r, float g, float blue, float a) => new Color(r, g, blue, a))
                .Text(c => "(" + ValueText.Float(c.r) + ", " + ValueText.Float(c.g) + ", " + ValueText.Float(c.b) + ", " + ValueText.Float(c.a) + ")");
            b.AddProperty("r", c => c.r, (Color c, float r) => { c.r = r; return c; });
            b.AddProperty("g", c => c.g, (Color c, float g) => { c.g = g; return c; });
            b.AddProperty("b", c => c.b, (Color c, float blue) => { c.b = blue; return c; });
            b.AddProperty("a", c => c.a, (Color c, float a) => { c.a = a; return c; });
            b.AddFunction("Lerp", (Color x, Color y, float t) => Color.LerpUnclamped(x, y, t));
            b.AddOperator(BinaryOperator.Add, (Color x, Color y) => x + y);
            b.AddOperator(BinaryOperator.Multiply, (Color c, float f) => c * f);
            return b;
        }

        /// <summary>
        /// Quaternion as a value type (identity by default, (x, y, z, w) literals), Euler, AngleAxis,
        /// LookRotation, Slerp, Inverse, Angle, the settable q.EulerAngles, Quaternion * Quaternion and
        /// Quaternion * Vector3. Call AddVectors first.
        /// </summary>
        public static TinyLangBuilder AddQuaternion(TinyLangBuilder b)
        {
            b.AddValueType<Quaternion>()
                .Constructor((float x, float y, float z, float w) => new Quaternion(x, y, z, w))
                .Text(q => "(" + ValueText.Float(q.x) + ", " + ValueText.Float(q.y) + ", " + ValueText.Float(q.z) + ", " + ValueText.Float(q.w) + ")")
                .Type.defaultValue = Quaternion.identity;
            b.AddFunction("Euler", (Vector3 euler) => Quaternion.Euler(euler));
            b.AddFunction("AngleAxis", (float degrees, Vector3 axis) => Quaternion.AngleAxis(degrees, axis));
            b.AddFunction("LookRotation", (Vector3 forward) => Quaternion.LookRotation(forward));
            b.AddFunction("LookRotation", (Vector3 forward, Vector3 up) => Quaternion.LookRotation(forward, up));
            b.AddFunction("Slerp", (Quaternion x, Quaternion y, float t) => Quaternion.SlerpUnclamped(x, y, t));
            b.AddFunction("Inverse", (Quaternion q) => Quaternion.Inverse(q));
            b.AddFunction("Angle", (Quaternion x, Quaternion y) => Quaternion.Angle(x, y));
            b.AddProperty("EulerAngles", q => q.eulerAngles, (Quaternion q, Vector3 euler) => { q.eulerAngles = euler; return q; });
            b.AddOperator(BinaryOperator.Multiply, (Quaternion x, Quaternion y) => x * y);
            b.AddOperator(BinaryOperator.Multiply, (Quaternion q, Vector3 v) => q * v);
            return b;
        }

        /// <summary>
        /// Transform as an object type (usable in [Ref] rows), with the settable Position, LocalPosition, Rotation,
        /// LocalRotation, EulerAngles and Scale (local), the read-only Forward, Right and Up, and the methods
        /// Translate and Rotate (in the transform's own space, like Unity's) and LookAt (a point or a Transform). Call AddVectors and AddQuaternion first.
        /// </summary>
        public static TinyLangBuilder AddTransform(TinyLangBuilder b)
        {
            b.AddClass<Transform>();
            b.AddProperty("Position", t => t.position, (Transform t, Vector3 v) => t.position = v);
            b.AddProperty("LocalPosition", t => t.localPosition, (Transform t, Vector3 v) => t.localPosition = v);
            b.AddProperty("Rotation", t => t.rotation, (Transform t, Quaternion q) => t.rotation = q);
            b.AddProperty("LocalRotation", t => t.localRotation, (Transform t, Quaternion q) => t.localRotation = q);
            b.AddProperty("EulerAngles", t => t.eulerAngles, (Transform t, Vector3 v) => t.eulerAngles = v);
            b.AddProperty("Scale", t => t.localScale, (Transform t, Vector3 v) => t.localScale = v);
            b.AddProperty("Forward", (Transform t) => t.forward);
            b.AddProperty("Right", (Transform t) => t.right);
            b.AddProperty("Up", (Transform t) => t.up);
            b.AddMethod("Translate", (Transform t, Vector3 v) => t.Translate(v));
            b.AddMethod("Rotate", (Transform t, Vector3 euler) => t.Rotate(euler));
            b.AddMethod("LookAt", (Transform t, Vector3 point) => t.LookAt(point));
            b.AddMethod("LookAt", (Transform t, Transform target) => t.LookAt(target));
            return b;
        }

        /// <summary>
        /// Camera as an object type (usable in [Ref] rows), the global mainCamera (Camera.main), the settable
        /// FieldOfView, OrthographicSize and BackgroundColor, and the point conversion methods ScreenToWorldPoint,
        /// WorldToScreenPoint, ViewportToWorldPoint and WorldToViewportPoint. Call AddVectors and AddColor first.
        /// </summary>
        public static TinyLangBuilder AddCamera(TinyLangBuilder b)
        {
            b.AddClass<Camera>();
            b.AddGlobal("mainCamera", () => Camera.main);
            b.AddProperty("FieldOfView", c => c.fieldOfView, (Camera c, float degrees) => c.fieldOfView = degrees);
            b.AddProperty("OrthographicSize", c => c.orthographicSize, (Camera c, float size) => c.orthographicSize = size);
            b.AddProperty("BackgroundColor", c => c.backgroundColor, (Camera c, Color color) => c.backgroundColor = color);
            b.AddMethod("ScreenToWorldPoint", (Camera c, Vector3 p) => c.ScreenToWorldPoint(p));
            b.AddMethod("WorldToScreenPoint", (Camera c, Vector3 p) => c.WorldToScreenPoint(p));
            b.AddMethod("ViewportToWorldPoint", (Camera c, Vector3 p) => c.ViewportToWorldPoint(p));
            b.AddMethod("WorldToViewportPoint", (Camera c, Vector3 p) => c.WorldToViewportPoint(p));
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
        /// Time.deltaTime...), read again on every use, and the waits in step with Unity's main loop:
        /// wait Seconds(t) (replacing the core's) and wait Frame(), both ticked by <see cref="TinyRunner"/>.
        /// </summary>
        public static TinyLangBuilder AddUnityTime(TinyLangBuilder b)
        {
            b.AddWait("Seconds", (float seconds) => new UnitySecondsWait(seconds));
            b.AddWait("Frame", () => new FrameWait());
            b.AddGlobal("time", () => Time.time);
            b.AddGlobal("deltaTime", () => Time.deltaTime);
            b.AddGlobal("fixedDeltaTime", () => Time.fixedDeltaTime);
            b.AddGlobal("unscaledDeltaTime", () => Time.unscaledDeltaTime);
            return b;
        }

        /// <summary>
        /// Log, Warning and Error, each as (value) and (value, value), to the Unity console
        /// (Debug.Log, Debug.LogWarning, Debug.LogError). They take any value: Log(enemies), Log("hp", hp).
        /// </summary>
        public static TinyLangBuilder AddLogging(TinyLangBuilder b)
        {
            b.AddFunction("Log", (object value) => Debug.Log(b.Text(value)));
            b.AddFunction("Log", (object text, object value) => Debug.Log(b.Text(text) + " " + b.Text(value)));
            b.AddFunction("Warning", (object value) => Debug.LogWarning(b.Text(value)));
            b.AddFunction("Warning", (object text, object value) => Debug.LogWarning(b.Text(text) + " " + b.Text(value)));
            b.AddFunction("Error", (object value) => Debug.LogError(b.Text(value)));
            b.AddFunction("Error", (object text, object value) => Debug.LogError(b.Text(text) + " " + b.Text(value)));
            return b;
        }
    }
}
