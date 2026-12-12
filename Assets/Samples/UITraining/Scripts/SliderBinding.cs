using UnityEngine;
using UnityEngine.UI;
using SharedState;

namespace Tiny.Samples;

/// <summary>Keeps the Slider and a float state in sync, both ways.</summary>
[RequireComponent(typeof(Slider))]
public class SliderBinding : MonoBehaviour
{
	[SerializeField] UniRef<IFloatState> state;
	Slider slider;

	void Awake()
	{
		slider = GetComponent<Slider>();
		state.Interface.Value = slider.value;
		slider.onValueChanged.AddListener(v => state.Interface.Value = v);
		state.Interface.OnChanged += Show;
	}

	void OnDestroy() => state.Interface.OnChanged -= Show;

	void Show() => slider.SetValueWithoutNotify(state.Interface.Value);
}
