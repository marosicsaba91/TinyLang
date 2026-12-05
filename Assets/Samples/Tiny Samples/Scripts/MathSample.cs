using UnityEngine;

namespace Tiny.Samples
{
	/// <summary>The math library: Clamp01, Remap, Lerp, Round...</summary>
	public class MathSample : MonoBehaviour
	{
		public UniMethod<UniLang, float, float> falloff;

		void Start()
		{
			for (float distance = 0; distance <= 12; distance += 3)
				Debug.Log($"Explosion damage at {distance} m: {falloff.Run(distance, this)}", this);
		}
	}
}
