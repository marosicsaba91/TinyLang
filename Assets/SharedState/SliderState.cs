using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace SharedState;

/// <summary>The Slider as a float state: its value.</summary>
[RequireComponent(typeof(Slider))]
public class SliderState : ControlState<Slider, float>, IFloatState
{
	protected override float Read(Slider control) => control.value;

	protected override void Write(Slider control, float value, bool notify)
	{
		if (notify) control.value = value;
		else control.SetValueWithoutNotify(value);
	}

	protected override UnityEvent<float> Changed(Slider control) => control.onValueChanged;
}
