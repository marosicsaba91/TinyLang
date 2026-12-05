namespace Tiny.Samples.FunctionPlotter
{
    /// <summary>
    /// The Function Plotter's language: the math basics, Vector3 literals, time and Log. It doesn't
    /// call base.Define: it picks its library sets itself. It still is a UniLang, so Vector3 values
    /// convert to and from Unity's Vector3.
    /// </summary>
    public class PlotLang : UniLang
    {
        protected override void Define(TinyLangBuilder b)
        {
            // Abs, Clamp, Sin, Cos, Tan, Pow, Sqrt, Lerp, Remap, PI...
            TinyLibrary.AddMathBasics(b);
            // Vector3 literals: point = (x, y, z). Vector2 comes along with them.
            TinyLibrary_Unity.AddVectors(b);
            // time, deltaTime... and Log, Warning, Error
            TinyLibrary_Unity.AddUnityTime(b);
            TinyLibrary_Unity.AddLogging(b);
        }
    }
}
