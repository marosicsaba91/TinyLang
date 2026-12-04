namespace Tiny.Samples.FunctionPlotter
{
    public enum CurvePreset
    {
        Circle,
        Lissajous,
        Helix,
        Rose,
        Wobble,
    }

    /// <summary>The starting scripts of the Function Plotter. Each maps t (0..1) to a point.</summary>
    public static class CurvePresets
    {
        const string Rows =
            "[In] float t = 0\n" +
            "[Out] Vector3 point = (0, 0, 0)\n";

        public static string Code(CurvePreset preset)
        {
            switch (preset)
            {
                case CurvePreset.Circle:
                    return Rows +
                           "float radius = 3\n" +
                           "float a = 2 * PI * t\n" +
                           "point = (radius * Cos(a), radius * Sin(a), 0)";

                case CurvePreset.Lissajous:
                    return Rows +
                           "// Try other whole numbers for fx and fy\n" +
                           "float fx = 3\n" +
                           "float fy = 2\n" +
                           "float a = 2 * PI * t\n" +
                           "point = (3 * Sin(fx * a + PI / 2), 3 * Sin(fy * a), 0)";

                case CurvePreset.Helix:
                    return Rows +
                           "float turns = 5\n" +
                           "float radius = 1.5\n" +
                           "float a = 2 * PI * turns * t\n" +
                           "point = (radius * Cos(a), Lerp(-3, 3, t), radius * Sin(a))";

                case CurvePreset.Rose:
                    return Rows +
                           "// k = 4 gives 8 petals, an odd k gives k petals\n" +
                           "float k = 4\n" +
                           "float a = 2 * PI * t\n" +
                           "float r = 3 * Cos(k * a)\n" +
                           "point = (r * Cos(a), r * Sin(a), 0)";

                case CurvePreset.Wobble:
                    return Rows +
                           "// Moves on its own: it reads time\n" +
                           "float a = 2 * PI * t\n" +
                           "float r = 2.5 + 0.5 * Sin(6 * a + 3 * time)\n" +
                           "float z = 0.8 * Sin(4 * a - time)\n" +
                           "point = (r * Cos(a), r * Sin(a), z)";

                default:
                    return Rows + "point = (t, 0, 0)";
            }
        }
    }
}
