using UnityEngine;

namespace Tiny.Samples
{
	/// <summary>for and while loops, ++ / --.</summary>
	public class LoopsSample : MonoBehaviour
	{
		public UniMethod<UniLang, int, (int evens, int odds, int steps)> count;

		void Start()
		{
			(int evens, int odds, int steps) = count.Run(27, this);
			Debug.Log($"1..27: {evens} even, {odds} odd numbers; 27 reaches 1 in {steps} Collatz steps", this);
		}
	}
}
