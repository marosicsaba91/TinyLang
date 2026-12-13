using System.Collections.Generic;
using SharedState;
using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>One number in, a list out: the prime factors of the slider's value.</summary>
public class PrimeFactors : MonoBehaviour
{
	[SerializeField] SliderState number;
	[SerializeField] Text label;
	[SerializeField] TinyUnityMethod<SampleLang, int, List<int>> factorize;

	void OnEnable()
	{
		number.OnChanged += Show;
		Show();
	}

	void OnDisable() => number.OnChanged -= Show;

	void Show()
	{
		int n = Mathf.RoundToInt(number.Value);
		List<int> factors = factorize.Run(n, this);
		label.text = $"{n} = {string.Join(" × ", factors)}";
	}
}
