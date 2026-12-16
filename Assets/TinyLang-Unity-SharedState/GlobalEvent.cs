using System;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace SharedState;

/// <summary>A shared event as an asset. Each Play mode starts as never raised.</summary>
[CreateAssetMenu(menuName = "Shared State/Global Event")]
public class GlobalEvent : ScriptableObject, IEvent
{
	public bool debugLogRaised;

	public event Action Raised;
	public float LastRaisedTime { get; private set; } = -1;

	public void Raise()
	{
		LastRaisedTime = Time.time;
		if (debugLogRaised) Debug.Log($"{name} raised", this);
		Raised?.Invoke();
	}

#if UNITY_EDITOR
	void OnEnable() => EditorApplication.playModeStateChanged += ResetOnPlay;
	void OnDisable() => EditorApplication.playModeStateChanged -= ResetOnPlay;

	void ResetOnPlay(PlayModeStateChange change)
	{
		if (change == PlayModeStateChange.ExitingEditMode) LastRaisedTime = -1;
	}
#endif
}
