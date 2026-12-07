using UnityEngine;
using None = System.ValueTuple;

namespace Tiny.Samples;

/// <summary>A coroutine runs over frames: WaitSeconds, WaitFrame, WaitUntil.</summary>
public class WaitsSample : MonoBehaviour
{
	public TinyUnityCoroutine<UniLang, int, None> countdown;

	void Start() => countdown.Run(3, this);
}