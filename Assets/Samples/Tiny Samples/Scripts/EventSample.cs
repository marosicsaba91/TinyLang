using UnityEngine;

namespace Tiny.Samples;

/// <summary>TinyUnityEvents: scripts that run while listened to, start over when they end, and invoke C#. In Play mode, change the states in the Inspector.</summary>
public class EventSample : MonoBehaviour
{
	public TinyUnityEvent<SampleLang, int> milestone;
	public TinyUnityEvent<SampleLang> leverMoved;

	void OnEnable()
	{
		milestone.Invoked += OnMilestone;
		leverMoved.Invoked += OnLeverMoved;
	}

	void OnDisable()
	{
		milestone.Invoked -= OnMilestone;
		leverMoved.Invoked -= OnLeverMoved;
	}

	void OnMilestone(int score) => Debug.Log("Milestone: " + score, this);

	void OnLeverMoved() => Debug.Log("A lever moved", this);
}
