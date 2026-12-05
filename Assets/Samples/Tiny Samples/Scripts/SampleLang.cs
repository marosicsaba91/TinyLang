using UnityEngine;

namespace Tiny.Samples
{
	/// <summary>UniLang plus what the samples need: Transform (with @Ref) and Color as a value type.</summary>
	public class SampleLang : UniLang
	{
		protected override void Define(TinyLangBuilder b)
		{
			base.Define(b);
			TinyLibrary_Unity.AddTransform(b);
			b.AddValueType<Color>().Constructor((float r, float g, float blue) => new Color(r, g, blue));
		}
	}
}
