using UnityEngine;
using UnityEngine.UI;
using SharedState;

namespace Tiny.Samples;

/// <summary>Keeps the Slider and a float state in sync, both ways.</summary>
[RequireComponent(typeof(Slider))]
public class SliderBinding : MonoBehaviour
{
	[SerializeField] UniRef<IFloatState> state;

	void Awake()
	{
		Slider slider = GetComponent<Slider>();
		IFloatState state = this.state.Interface;
		state.Value = slider.value;
		slider.onValueChanged.AddListener(v => state.Value = v);
		state.Changed += () => slider.SetValueWithoutNotify(state.Value);
	}
}
