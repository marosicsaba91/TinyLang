using System;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace SharedState;

/// <summary>A shared event on a GameObject.</summary>
public class SharedEvent : MonoBehaviour, IEvent
{
	public event Action Raised;
	public float LastRaisedTime { get; private set; } = -1;

	public void Raise()
	{
		LastRaisedTime = Time.time;
		Raised?.Invoke();
	}
}

#if UNITY_EDITOR
/// <summary>When the event was last raised, and a button to raise it by hand (enabled in Play mode).</summary>
public abstract class EventEditor : UnityEditor.Editor
{
	public override void OnInspectorGUI()
	{
		DrawDefaultInspector();
		IEvent e = (IEvent)target;
		using EditorGUI.DisabledScope disabled = new(!Application.isPlaying);
		EditorGUILayout.LabelField("Last raised", e.LastRaisedTime < 0 ? "never" : $"{e.LastRaisedTime:0.00} s");
		if (GUILayout.Button("Raise")) e.Raise();
	}

	public override bool RequiresConstantRepaint() => Application.isPlaying;
}

[CustomEditor(typeof(SharedEvent))]
public class SharedEventEditor : EventEditor { }

[CustomEditor(typeof(ButtonEvent))]
public class ButtonEventEditor : EventEditor { }

[CustomEditor(typeof(GlobalEvent))]
public class GlobalEventEditor : EventEditor { }
#endif
