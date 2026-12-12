using UnityEngine;
using None = System.ValueTuple;

namespace Tiny.Samples;

/// <summary>Parallel tasks: fork, wait any / wait all, stop and a task's progress (prog, Progress). The lamp blinks while two bars race.</summary>
public class ForkSample : MonoBehaviour
{
	public TinyUnityCoroutine<SampleLang, None, None> show;

	void Start() => show.Run(default, this);
}
