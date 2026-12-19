using System;
using UnityEngine;
using UnityEngine.UI;

namespace Tiny;

/// <summary>The Button as an event, with no event object in between: each click raises it. Also IChanging (OnChanged on each raise).</summary>
[RequireComponent(typeof(Button))]
public class ButtonEvent : MonoBehaviour, IEvent, IChanging
{
	public event Action Raised;
	public event Action OnChanged;
	public float LastRaisedTime { get; private set; } = -1;

	void Awake() => GetComponent<Button>().onClick.AddListener(Raise);

	public void Raise()
	{
		LastRaisedTime = Time.time;
		Raised?.Invoke();
		OnChanged?.Invoke();
	}
}

#if UNITY_EDITOR
[UnityEditor.CustomEditor(typeof(ButtonEvent))]
public class ButtonEventEditor : EventEditor { }
#endif
