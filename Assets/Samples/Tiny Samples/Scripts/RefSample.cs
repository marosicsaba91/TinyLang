using UnityEngine;
using None = System.ValueTuple;

namespace Tiny.Samples
{
	/// <summary>@Ref: scene objects picked in the Inspector, used through the language's functions.</summary>
	public class RefSample : MonoBehaviour
	{
		public UniCoroutine<SampleLang, None, None> swing;

		void Start() => swing.Run(default, this);
	}
}
