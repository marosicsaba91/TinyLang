using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>Shows a slider's title and current value in its label, like "Damage: 20".</summary>
[RequireComponent(typeof(Slider))]
public class SliderValueText : MonoBehaviour
{
	[SerializeField] Text label;
	[SerializeField] string title;
	[SerializeField] string format = "0.#";

	Slider _slider;

	void Awake()
	{
		_slider = GetComponent<Slider>();
		_slider.onValueChanged.AddListener(Show);
		Show(_slider.value);
	}

	void OnDestroy() => _slider.onValueChanged.RemoveListener(Show);

	void Show(float value) => label.text = $"{title}: {value.ToString(format)}";
}
