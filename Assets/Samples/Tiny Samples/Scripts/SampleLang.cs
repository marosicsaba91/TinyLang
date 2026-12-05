namespace Tiny.Samples
{
	/// <summary>UniLang plus what the samples need: Transform (with @Ref) and Color.</summary>
	public class SampleLang : UniLang
	{
		protected override void Define(TinyLangBuilder b)
		{
			base.Define(b);
			TinyLibrary_Unity.AddTransform(b);
			TinyLibrary_Unity.AddColor(b);
		}
	}
}
