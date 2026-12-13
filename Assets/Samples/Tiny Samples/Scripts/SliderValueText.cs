using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>Shows a slider's current value in a Text.</summary>
[RequireComponent(typeof(Slider))]
public class SliderValueText : MonoBehaviour
{
	[SerializeField] Text text;
	[SerializeField] string format = "0.#";

	Slider _slider;

	void Awake()
	{
		_slider = GetComponent<Slider>();
		_slider.onValueChanged.AddListener(Show);
		Show(_slider.value);
	}

	void OnDestroy() => _slider.onValueChanged.RemoveListener(Show);

	void Show(float value) => text.text = value.ToString(format);
}
