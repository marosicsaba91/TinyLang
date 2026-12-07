using UnityEngine;
using None = System.ValueTuple;

namespace Tiny.Samples;

/// <summary>A coroutine runs over frames: wait Seconds, wait Frame, wait until.</summary>
public class WaitsSample : MonoBehaviour
{
	public TinyUnityCoroutine<UniLang, int, None> countdown;

	void Start() => countdown.Run(3, this);
}