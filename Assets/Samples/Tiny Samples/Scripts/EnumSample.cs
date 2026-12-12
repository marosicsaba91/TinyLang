using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

public enum Weather { Sunny, Cloudy, Rainy, Stormy }

/// <summary>A C# enum registered by the language (Weather in SampleLang): Weather.Rainy, w.Value, Weather(2) and Weather.All(). Each day the forecast becomes today.</summary>
public class EnumSample : MonoBehaviour
{
	public Weather today = Weather.Cloudy;
	public TinyUnityMethod<SampleLang, Weather, (Weather tomorrow, string report)> forecast;
	public Renderer todayIcon;
	public Renderer tomorrowIcon;
	public Text todayLabel;
	public Text tomorrowLabel;
	public Text reportLabel;
	public Color[] colors = { new(1f, 0.85f, 0.3f), new(0.7f, 0.72f, 0.75f), new(0.3f, 0.5f, 0.95f), new(0.45f, 0.3f, 0.6f) };

	float _next;

	void Update()
	{
		if (Time.time < _next) return;
		_next = Time.time + 1.5f;
		(Weather tomorrow, string report) = forecast.Run(today, this);
		todayIcon.material.color = colors[(int)today];
		tomorrowIcon.material.color = colors[(int)tomorrow];
		todayLabel.text = "Today\n" + today;
		tomorrowLabel.text = "Tomorrow\n" + tomorrow;
		reportLabel.text = report;
		today = tomorrow;
	}
}
