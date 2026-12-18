using System;
using System.Collections.Generic;
using Tiny;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace SharedState;

/// <summary>A state of any type: its value as an object and as text, for the Inspector and TextBinding.</summary>
public interface IBoxedState : IChanging
{
	const string FormatTooltip = "The .NET numeric format of the value as text (invariant culture), for example \"0\", \"0.00\" or \"#,##0\".";

	object BoxedValue { get; set; }
	/// <summary>The value as text: numbers in their format.</summary>
	string ToDisplayString();
}

public abstract class GlobalState : ScriptableObject, IBoxedState
{
	public bool debugLogChanged;

	public abstract object BoxedValue { get; set; }
	public abstract event Action OnChanged;
	public virtual string ToDisplayString() => BoxedValue?.ToString() ?? "";
}

/// <summary>A shared state as an asset. Each Play mode starts from default(T): its owner sets the value. The live value shows in the Inspector.</summary>
public abstract class GlobalState<T> : GlobalState, IStateSettable<T>
{
	[NonSerialized] T _value;

	public event ValueChanged<T> ValueChangedFromTo;
	public override event Action OnChanged;

	public T Value
	{
		get => _value;
		set
		{
			if (!EqualityComparer<T>.Default.Equals(_value, value)) SetValueWithForcedInvoke(value);
		}
	}

	public override object BoxedValue
	{
		get => _value;
		set => Value = (T)value;
	}

	public void SetValueWithForcedInvoke(T value)
	{
		T oldValue = _value;
		_value = value;
		if (debugLogChanged) Debug.Log($"{name} changed from {oldValue} to {_value}", this);
		ValueChangedFromTo?.Invoke(oldValue, _value);
		OnChanged?.Invoke();
	}

#if UNITY_EDITOR
	void OnEnable() => EditorApplication.playModeStateChanged += ResetOnPlay;
	void OnDisable() => EditorApplication.playModeStateChanged -= ResetOnPlay;

	void ResetOnPlay(PlayModeStateChange change)
	{
		if (change == PlayModeStateChange.ExitingEditMode) _value = default;
	}
#endif
}

#if UNITY_EDITOR
/// <summary>The one Inspector of every state component and asset: its fields (the change log checkbox, the format), the live value (editable in Play mode) and the value as text.</summary>
[CustomEditor(typeof(State), true)]
public class StateEditor : UnityEditor.Editor
{
	public override void OnInspectorGUI()
	{
		DrawDefaultInspector();
		IBoxedState state = (IBoxedState)target;
		using EditorGUI.DisabledScope disabled = new(!Application.isPlaying);
		EditorGUI.BeginChangeCheck();
		object value = state.BoxedValue switch
		{
			bool b => EditorGUILayout.Toggle("Value", b),
			int i => EditorGUILayout.IntField("Value", i),
			float f => EditorGUILayout.FloatField("Value", f),
			string s => EditorGUILayout.TextField("Value", s),
			Vector2 v => EditorGUILayout.Vector2Field("Value", v),
			Vector3 v => EditorGUILayout.Vector3Field("Value", v),
			Color c => EditorGUILayout.ColorField("Value", c),
			Enum e => EditorGUILayout.EnumPopup("Value", e),
			null => EditorGUILayout.TextField("Value", ""),
			object o => o
		};
		if (EditorGUI.EndChangeCheck()) state.BoxedValue = value;
		EditorGUILayout.LabelField("As text", state.ToDisplayString());
	}

	public override bool RequiresConstantRepaint() => Application.isPlaying;
}

[CustomEditor(typeof(GlobalState), true)]
public class GlobalStateEditor : StateEditor { }
#endif
