using UnityEngine;

namespace Tiny.Samples
{
	/// <summary>return ends the run early.</summary>
	public class ReturnSample : MonoBehaviour
	{
		public UniMethod<UniLang, int, bool> isPrime;

		void Start()
		{
			string primes = "";
			for (int n = 0; n < 30; n++)
				if (isPrime.Run(n, this))
					primes += n + " ";
			Debug.Log("Primes below 30: " + primes, this);
		}
	}
}
