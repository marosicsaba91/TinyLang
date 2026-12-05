using UnityEngine;

namespace Tiny.Samples
{
	/// <summary>Variables keep their values from one run to the next.</summary>
	public class KeptValuesSample : MonoBehaviour
	{
		public UniMethod<UniLang, float, float> average;

		void Start()
		{
			foreach (float value in new[] { 2f, 4f, 9f })
				Debug.Log($"Added {value}, average so far: {average.Run(value, this)}", this);
		}
	}
}
