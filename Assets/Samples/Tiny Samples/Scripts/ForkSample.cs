using UnityEngine;
using None = System.ValueTuple;

namespace Tiny.Samples
{
	/// <summary>Parallel tasks: fork, WaitAny / WaitAll, Stop and a task's progress (prog).</summary>
	public class ForkSample : MonoBehaviour
	{
		public UniCoroutine<UniLang, None, None> show;

		void Start() => show.Run(default, this);
	}
}
