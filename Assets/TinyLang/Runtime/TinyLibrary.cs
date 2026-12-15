using System;
using Tiny.Compiler;
using Tiny.Runtime;

namespace Tiny
{
    /// <summary>
    /// Opt-in function sets for a <see cref="TinyLang"/>. A language has only its operators until its
    /// Define adds some: <c>TinyLibrary.AddMathBasics(b);</c>. The Unity sets (vectors, time, Log) are
    /// in TinyLibrary_Unity.
    /// </summary>
    public static class TinyLibrary
    {
        /// <summary>
        /// Abs, Sign, Min, Max, Clamp (int and float), Clamp01, Round(x) / Floor / Ceil (to int), Round(x, digits), Sin, Cos, Tan, Pow, Sqrt,
        /// Lerp, Remap (float) and the globals PI, Deg2Rad and Rad2Deg.
        /// </summary>
        public static TinyLangBuilder AddMathBasics(TinyLangBuilder b)
        {
            AddMathBasics(b.Schema);
            return b;
        }

        /// <summary>The same as <see cref="AddMathBasics(TinyLangBuilder)"/>, on a bare schema.</summary>
        public static LanguageSchema AddMathBasics(LanguageSchema s)
        {
            TinyType i = TinyType.@int, f = TinyType.@float;

            s.AddFunction("Abs", i, i).Named("value").Implement<int, int>(AbsInt);
            s.AddFunction("Abs", f, f).Named("value").Implement((float v) => Math.Abs(v));
            s.AddFunction("Sign", i, i).Named("value").Implement((int v) => Math.Sign(v));
            s.AddFunction("Sign", f, f).Named("value").Implement((float v) => float.IsNaN(v) ? 0f : Math.Sign(v));
            s.AddFunction("Min", i, i, i).Named("a", "b").Implement((int x, int y) => Math.Min(x, y));
            s.AddFunction("Min", f, f, f).Named("a", "b").Implement((float x, float y) => Math.Min(x, y));
            s.AddFunction("Max", i, i, i).Named("a", "b").Implement((int x, int y) => Math.Max(x, y));
            s.AddFunction("Max", f, f, f).Named("a", "b").Implement((float x, float y) => Math.Max(x, y));
            s.AddFunction("Clamp", i, i, i, i).Named("value", "min", "max").Implement<int, int, int, int>(ClampInt);
            s.AddFunction("Clamp", f, f, f, f).Named("value", "min", "max").Implement<float, float, float, float>(ClampFloat);
            s.AddFunction("Clamp01", f, f).Named("value").Implement((float v) => ClampFloat(v, 0, 1));
            s.AddFunction("Round", f, f, i).Named("value", "digits").Implement<float, int, float>(Round);
            s.AddFunction("Round", i, f).Named("value").Implement((float v) => unchecked((int)Math.Round(v, MidpointRounding.AwayFromZero)));
            s.AddFunction("Floor", i, f).Named("value").Implement((float v) => unchecked((int)Math.Floor(v)));
            s.AddFunction("Ceil", i, f).Named("value").Implement((float v) => unchecked((int)Math.Ceiling(v)));

            s.AddFunction("Sin", f, f).Named("radians").Implement((float v) => (float)Math.Sin(v));
            s.AddFunction("Cos", f, f).Named("radians").Implement((float v) => (float)Math.Cos(v));
            s.AddFunction("Tan", f, f).Named("radians").Implement((float v) => (float)Math.Tan(v));
            s.AddFunction("Pow", f, f, f).Named("value", "power").Implement((float v, float p) => (float)Math.Pow(v, p));
            s.AddFunction("Sqrt", f, f).Named("value").Implement((float v) => (float)Math.Sqrt(v));
            s.AddFunction("Lerp", f, f, f, f).Named("start", "end", "t").Implement<float, float, float, float>(Lerp);
            s.AddFunction("Remap", f, f, f, f, f, f).Named("value", "fromMin", "fromMax", "toMin", "toMax").Implement<float, float, float, float, float, float>(Remap);

            s.AddGlobal("PI", f).Implement(() => (float)Math.PI);
            // Like Unity's Mathf: degrees * Deg2Rad gives radians, radians * Rad2Deg degrees.
            s.AddGlobal("Deg2Rad", f).Implement(() => (float)(Math.PI / 180));
            s.AddGlobal("Rad2Deg", f).Implement(() => (float)(180 / Math.PI));
            return s;
        }

        // Min and Max of the clamp are not checked: with min > max the result is max (no exception).
        static int ClampInt(int x, int min, int max) => x < min ? (min > max ? max : min) : x > max ? max : x;
        static float ClampFloat(float x, float min, float max) => x < min ? (min > max ? max : min) : x > max ? max : x;

        static int AbsInt(int x) => x == int.MinValue ? int.MaxValue : Math.Abs(x);

        /// <summary>Unclamped: t outside 0..1 extrapolates.</summary>
        static float Lerp(float start, float end, float t) => start + (end - start) * t;

        /// <summary>Maps x from fromMin..fromMax to toMin..toMax, unclamped. An empty source range gives toMin.</summary>
        static float Remap(float x, float fromMin, float fromMax, float toMin, float toMax) =>
            fromMax == fromMin ? toMin : Lerp(toMin, toMax, (x - fromMin) / (fromMax - fromMin));

        /// <summary>Rounds half away from zero (2.5 → 3), to 0..7 decimal digits.</summary>
        static float Round(float x, int digits)
        {
            if (float.IsNaN(x) || float.IsInfinity(x) || Math.Abs(x) > 1e15f) return x; // already whole, and fits decimal
            if (digits < 0) digits = 0;
            if (digits > 7) digits = 7;
            return (float)Math.Round((decimal)x, digits, MidpointRounding.AwayFromZero);
        }
    }
}
