using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace SharedState;

/// <summary>The Toggle as a bool state: on or off.</summary>
[RequireComponent(typeof(Toggle))]
public class ToggleState : ControlState<Toggle, bool>, IBoolState
{
	protected override bool Read(Toggle control) => control.isOn;

	protected override void Write(Toggle control, bool value, bool notify)
	{
		if (notify) control.isOn = value;
		else control.SetIsOnWithoutNotify(value);
	}

	protected override UnityEvent<bool> Changed(Toggle control) => control.onValueChanged;
}
