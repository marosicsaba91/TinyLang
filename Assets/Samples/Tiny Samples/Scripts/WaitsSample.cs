using UnityEngine;
using None = System.ValueTuple;

namespace Tiny.Samples;

/// <summary>A coroutine runs over frames: wait Seconds, wait Frame, wait until. It counts down and launches the rocket.</summary>
public class WaitsSample : MonoBehaviour
{
	[SerializeField] TinyUnityCoroutine<SampleLang, int, None> countdown;

	void Start() => countdown.Run(3, this);
}
