namespace Tiny.Samples;

/// <summary>UniLang plus what the samples need: Transform references and Color as a value type.</summary>
public class SampleLang : UniLang
{
	protected override void Define(TinyLangBuilder b)
	{
		TinyLibrary.AddMathBasics(b);
		TinyLibrary_Unity.AddVectors(b);
		TinyLibrary_Unity.AddQuaternion(b);
		TinyLibrary_Unity.AddTransform(b);
		TinyLibrary_Unity.AddColor(b);
		TinyLibrary_Unity.AddUnityTime(b);
		TinyLibrary_Unity.AddRandom(b);
		TinyLibrary_Unity.AddLogging(b);
	}
}