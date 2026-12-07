using UnityEngine;
using None = System.ValueTuple;

namespace Tiny.Samples;

/// <summary>Picks a random point every few seconds and moves towards it.</summary>
public class WanderSample : MonoBehaviour
{
	public TinyUnityCoroutine<SampleLang, Transform, None> wander;

	void Start() => wander.Run(transform, this);
}
