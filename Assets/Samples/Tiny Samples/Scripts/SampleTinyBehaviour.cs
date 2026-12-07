using UnityEngine;
using None = System.ValueTuple;

namespace Tiny.Samples;

public class SampleTinyBehaviour : MonoBehaviour
{ 
	public TinyUnityCoroutine<SampleLang, None, None> behaviour;
	void Start() => behaviour.Run(default, this);
}
