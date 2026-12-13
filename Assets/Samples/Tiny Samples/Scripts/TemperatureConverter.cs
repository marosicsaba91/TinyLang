using SharedState;
using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>One slider value in the unit the dropdown picks, six conversion functions, all three units out, one per line.</summary>
public class TemperatureConverter : MonoBehaviour
{
	enum TemperatureUnit { Fahrenheit, Celsius, Kelvin }

	[SerializeField] Slider slider;
	[SerializeField] DropdownState unit;
	[SerializeField] Text label;
	[SerializeField] TinyUnityMethod<SampleLang, float, float> fahrenheitToCelsius;
	[SerializeField] TinyUnityMethod<SampleLang, float, float> fahrenheitToKelvin;
	[SerializeField] TinyUnityMethod<SampleLang, float, float> celsiusToFahrenheit;
	[SerializeField] TinyUnityMethod<SampleLang, float, float> celsiusToKelvin;
	[SerializeField] TinyUnityMethod<SampleLang, float, float> kelvinToFahrenheit;
	[SerializeField] TinyUnityMethod<SampleLang, float, float> kelvinToCelsius;

	static readonly Vector2[] Ranges = { new(-40, 212), new(-40, 100), new(233, 373) };

	TemperatureUnit _unit;

	void OnEnable()
	{
		_unit = (TemperatureUnit)unit.Value;
		slider.onValueChanged.AddListener(Show);
		unit.OnChanged += UnitChanged;
		Show(slider.value);
	}

	void OnDisable()
	{
		slider.onValueChanged.RemoveListener(Show);
		unit.OnChanged -= UnitChanged;
	}

	// Keeps the temperature: the slider's value is converted to the new unit.
	void UnitChanged()
	{
		float[] all = Convert(slider.value, _unit);
		_unit = (TemperatureUnit)unit.Value;
		Vector2 range = Ranges[(int)_unit];
		slider.minValue = range.x;
		slider.maxValue = range.y;
		slider.value = all[(int)_unit];
		Show(slider.value);
	}

	void Show(float value)
	{
		float[] all = Convert(value, _unit);
		label.text = $"{all[0]:0.#} °F\n{all[1]:0.#} °C\n{all[2]:0.#} K";
	}

	float[] Convert(float value, TemperatureUnit from) => from switch
	{
		TemperatureUnit.Fahrenheit => new[] { value, fahrenheitToCelsius.Run(value, this), fahrenheitToKelvin.Run(value, this) },
		TemperatureUnit.Celsius => new[] { celsiusToFahrenheit.Run(value, this), value, celsiusToKelvin.Run(value, this) },
		_ => new[] { kelvinToFahrenheit.Run(value, this), kelvinToCelsius.Run(value, this), value },
	};
}
