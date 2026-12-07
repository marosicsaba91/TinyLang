using UnityEngine;

namespace Tiny.Samples;

public enum Weather { Sunny, Cloudy, Rainy, Stormy }

/// <summary>A C# enum registered by the language (Weather in SampleLang): Weather.Rainy, w.Value, Weather(2) and Weather.All().</summary>
public class EnumSample : MonoBehaviour
{
	public Weather today = Weather.Cloudy;
	public TinyUnityMethod<SampleLang, Weather, (Weather tomorrow, string report)> forecast;

	void Start()
	{
		(Weather tomorrow, string report) = forecast.Run(today, this);
		Debug.Log($"{today} today, {tomorrow} tomorrow: {report}", this);
	}
}
