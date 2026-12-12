namespace Tiny.Samples;

public class SampleLang : UniLang
{
	protected override void Define(TinyLangBuilder b)
	{
		TinyLibrary.AddMathBasics(b);
		TinyLibrary_Unity.AddVectors(b);
		TinyLibrary_Unity.AddQuaternion(b);
		TinyLibrary_Unity.AddTransform(b);
		TinyLibrary_Unity.AddColor(b);
		SharedStateLibrary.AddBasicStateTypes(b);
		TinyLibrary_Unity.AddUnityTime(b);
		TinyLibrary_Unity.AddRandom(b);
		TinyLibrary_Unity.AddLogging(b);
		b.AddEnum<Weather>();
	}
}