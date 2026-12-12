using SharedState;
using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>TinyUnityEvents: each script listens to UI items and decides when to invoke; C# only shows the reaction.</summary>
public class EventSample : MonoBehaviour
{
	[SerializeField] TinyUnityEvent<SampleLang> leverMoved;
	[SerializeField] TinyUnityEvent<SampleLang, float> pressureAlarm;
	[SerializeField] TinyUnityEvent<SampleLang, int> combo;
	[SerializeField] Transform bell;
	[SerializeField] Renderer lamp;
	[SerializeField] Transform star;
	[SerializeField] SliderState pressure;
	[SerializeField] Text pressureLabel;
	[SerializeField] Text comboLabel;

	float _leverTime = -10;
	float _alarmTime = -10;
	float _spin;

	void OnEnable()
	{
		leverMoved.Invoked += OnLeverMoved;
		pressureAlarm.Invoked += OnPressureAlarm;
		combo.Invoked += OnCombo;
	}

	void OnDisable()
	{
		leverMoved.Invoked -= OnLeverMoved;
		pressureAlarm.Invoked -= OnPressureAlarm;
		combo.Invoked -= OnCombo;
	}

	void Update()
	{
		bell.localScale = Vector3.one * (1 + Pop(_leverTime));

		float alarm = Pop(_alarmTime);
		lamp.material.color = Color.Lerp(new Color(0.25f, 0.1f, 0.1f), new Color(1, 0.15f, 0.1f), alarm);
		lamp.transform.localScale = Vector3.one * (1 + 0.3f * alarm);
		pressureLabel.text = $"Pressure: {pressure.Value:0}";
		pressureLabel.color = Color.Lerp(Color.white, new Color(1, 0.3f, 0.2f), alarm);

		star.Rotate(0, 0, _spin * Time.deltaTime);
		_spin = Mathf.MoveTowards(_spin, 0, 720 * Time.deltaTime);
		comboLabel.color = Color.Lerp(new Color(1, 1, 1, 0.4f), Color.white, _spin / 720);
	}

	static float Pop(float since) => Mathf.Max(0, 1 - (Time.time - since) * 2);

	void OnLeverMoved() => _leverTime = Time.time;

	void OnPressureAlarm(float level) => _alarmTime = Time.time;

	void OnCombo(int hits)
	{
		_spin = 360 + hits * 180;
		comboLabel.text = $"Combo x{hits}";
	}
}
