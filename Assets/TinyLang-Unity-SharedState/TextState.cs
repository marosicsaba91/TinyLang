using System;
using UnityEngine;
using UnityEngine.UI;

namespace SharedState;

/// <summary>The Text as a string state, with no state object in between: setting Value shows it.</summary>
[RequireComponent(typeof(Text))]
public class TextState : MonoBehaviour, IString
{
	public bool debugLogChanged;

	Text _text;

	public event ValueChanged<string> ValueChangedFromTo;
	public event Action OnChanged;

	Text Text => _text ? _text : _text = GetComponent<Text>();

	public string Value
	{
		get => Text.text;
		set
		{
			if (Text.text != value) SetValueWithForcedInvoke(value);
		}
	}

	public void SetValueWithForcedInvoke(string value)
	{
		string old = Text.text;
		Text.text = value;
		if (debugLogChanged) Debug.Log($"{name} changed from {old} to {value}", this);
		ValueChangedFromTo?.Invoke(old, value);
		OnChanged?.Invoke();
	}
}
