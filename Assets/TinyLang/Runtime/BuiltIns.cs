using System;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    /// <summary>
    /// Implementations of the standard library (Min, Max, Clamp, Abs, Round, Select) and the task
    /// intrinsics (Stop, IsRunning, Progress). Used for a function that has no HostData of its own.
    /// Waits are not here: they need the coroutine runner.
    /// </summary>
    static class BuiltIns
    {
        public static bool TryInvoke(FunctionSymbol fn, object[] a, out object result)
        {
            result = null;
            bool isInt = fn.ReturnType == TinyType.Int;
            switch (fn.Name)
            {
                case "Min" when fn.Parameters.Length == 2 && fn.ReturnType.IsNumeric:
                    result = isInt ? (object)Math.Min((int)a[0], (int)a[1]) : Math.Min((float)a[0], (float)a[1]);
                    return true;
                case "Max" when fn.Parameters.Length == 2 && fn.ReturnType.IsNumeric:
                    result = isInt ? (object)Math.Max((int)a[0], (int)a[1]) : Math.Max((float)a[0], (float)a[1]);
                    return true;
                case "Clamp" when fn.Parameters.Length == 3 && fn.ReturnType.IsNumeric:
                    result = isInt ? (object)ClampInt((int)a[0], (int)a[1], (int)a[2]) : ClampFloat((float)a[0], (float)a[1], (float)a[2]);
                    return true;
                case "Abs" when fn.Parameters.Length == 1 && fn.ReturnType.IsNumeric:
                    result = isInt ? (object)AbsInt((int)a[0]) : Math.Abs((float)a[0]);
                    return true;
                case "Round" when fn.Parameters.Length == 2 && fn.ReturnType == TinyType.Float:
                    result = Round((float)a[0], (int)a[1]);
                    return true;
                case "Select" when fn.Parameters.Length == 3:
                    result = (bool)a[0] ? a[1] : a[2];
                    return true;
            }

            if (!fn.IsIntrinsic) return false;
            switch (fn.Name)
            {
                case "Stop":
                    foreach (object t in a) (t as TaskHandle)?.Stop();
                    return true;
                case "IsRunning":
                    result = a[0] is TaskHandle running && running.IsRunning;
                    return true;
                case "Progress":
                    result = a[0] is TaskHandle p ? p.Progress : 1f;
                    return true;
            }
            return false;
        }

        // Min and Max of the clamp are not checked: with min > max the result is max (no exception).
        static int ClampInt(int x, int min, int max) => x < min ? (min > max ? max : min) : x > max ? max : x;
        static float ClampFloat(float x, float min, float max) => x < min ? (min > max ? max : min) : x > max ? max : x;

        static int AbsInt(int x) => x == int.MinValue ? int.MaxValue : Math.Abs(x);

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
