using SharedState;
using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>Two sliders, two functions: moving either slider converts its value and sets the other one.</summary>
public class TemperatureConverter : MonoBehaviour
{
	[SerializeField] SliderState celsius;
	[SerializeField] SliderState fahrenheit;
	[SerializeField] Text label;
	[SerializeField] TinyUnityMethod<SampleLang, float, float> toFahrenheit;
	[SerializeField] TinyUnityMethod<SampleLang, float, float> toCelsius;

	bool _converting;

	void OnEnable()
	{
		celsius.OnChanged += FromCelsius;
		fahrenheit.OnChanged += FromFahrenheit;
		FromCelsius();
	}

	void OnDisable()
	{
		celsius.OnChanged -= FromCelsius;
		fahrenheit.OnChanged -= FromFahrenheit;
	}

	void FromCelsius() => Convert(celsius, fahrenheit, toFahrenheit);

	void FromFahrenheit() => Convert(fahrenheit, celsius, toCelsius);

	void Convert(SliderState from, SliderState to, TinyUnityMethod<SampleLang, float, float> function)
	{
		if (_converting) return;
		_converting = true;
		to.Value = function.Run(from.Value, this);
		_converting = false;
		label.text = $"{celsius.Value:0.#} °C = {fahrenheit.Value:0.#} °F";
	}
}
