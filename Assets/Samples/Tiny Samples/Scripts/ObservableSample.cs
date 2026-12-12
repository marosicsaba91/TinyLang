using UnityEngine;

namespace Tiny.Samples;

/// <summary>A TinyUnityObservable: a value computed from its links, run again when one of them changes. In Play mode, tick the levers' states in the Inspector.</summary>
public class ObservableSample : MonoBehaviour
{
	public TinyUnityObservable<SampleLang, (bool open, string text)> door;

	void OnEnable()
	{
		door.OnChanged += Report;
		Report();
	}

	void OnDisable() => door.OnChanged -= Report;

	void Report() => Debug.Log("Door: " + door.Value.text, this);
}
