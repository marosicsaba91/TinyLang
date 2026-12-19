using UnityEngine;
using UnityEngine.UI;

namespace Tiny;

/// <summary>Keeps the Slider and a float state in sync, both ways.</summary>
[RequireComponent(typeof(Slider))]
public class SliderBinding : MonoBehaviour
{
	[SerializeField, Implements(typeof(IState<float>))] Object state;
	IState<float> _state;
	Slider slider;

	void Awake()
	{
		slider = GetComponent<Slider>();
		_state = (IState<float>)state;
		_state.Value = slider.value;
		slider.onValueChanged.AddListener(v => _state.Value = v);
		_state.OnChanged += Show;
	}

	void OnDestroy() => _state.OnChanged -= Show;

	void Show() => slider.SetValueWithoutNotify(_state.Value);
}
