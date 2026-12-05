using UnityEngine;

namespace Tiny.Samples
{
	/// <summary>UniLang plus what the samples need: Transform references and Color as a value type.</summary>
	public class SampleLang : UniLang
	{
		protected override void Define(TinyLangBuilder b)
		{
			base.Define(b);
			b.AddObjectType<Transform>();
			b.AddFunction("Position", (Transform t) => t.position);
			b.AddFunction("MoveTo", (Transform t, Vector3 position) => { t.position = position; });
			b.AddValueType<Color>().Constructor((float r, float g, float blue) => new Color(r, g, blue));
		}
	}
}
