using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>Shows a slider's title and current value in its label, like "Damage: 20". An exponent other than 1 makes the value non-linear: value^exponent.</summary>
[RequireComponent(typeof(Slider))]
public class SliderValueText : MonoBehaviour
{
	[SerializeField] Text label;
	[SerializeField] string title;
	[SerializeField] string format = "0.#";
	[SerializeField] float exponent = 1;

	Slider _slider;

	public float Value => Mathf.Pow(_slider.value, exponent);

	void Awake()
	{
		_slider = GetComponent<Slider>();
		_slider.onValueChanged.AddListener(Show);
		Show(_slider.value);
	}

	void OnDestroy() => _slider.onValueChanged.RemoveListener(Show);

	void Show(float value) => label.text = $"{title}: {Mathf.Pow(value, exponent).ToString(format)}";
}
