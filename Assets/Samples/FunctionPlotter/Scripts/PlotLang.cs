namespace Tiny.Samples.FunctionPlotter;

public class PlotLang : UniLang
{
	protected override void Define(TinyLangBuilder b)
	{
		TinyLibrary.AddMathBasics(b);
		TinyLibrary_Unity.AddVectors(b);
		TinyLibrary_Unity.AddUnityTime(b);
		TinyLibrary_Unity.AddLogging(b);
	}
}