using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>One ball, one TinyUnityEvent: the script decides when to invoke and what message to show, the ball pops, flashes and shows the message.</summary>
[RequireComponent(typeof(Renderer))]
public class EventBall : MonoBehaviour
{
	[SerializeField] TinyUnityEvent<SampleLang, string> onEvent;
	[SerializeField] Text label;
	[SerializeField] Color flashColor = Color.white;

	Renderer _renderer;
	Color _color;
	Vector3 _size;
	float _time = -10;

	void Awake()
	{
		_renderer = GetComponent<Renderer>();
		_color = _renderer.material.color;
		_size = transform.localScale;
	}

	void OnEnable() => onEvent.Invoked += OnInvoked;

	void OnDisable() => onEvent.Invoked -= OnInvoked;

	void Update()
	{
		float since = Time.time - _time;
		float pop = Mathf.Max(0, 1 - since * 2);
		transform.localScale = _size * (1 + 0.5f * pop);
		_renderer.material.color = Color.Lerp(_color, flashColor, pop);
		Color color = label.color;
		color.a = Mathf.Clamp01(2 - since);
		label.color = color;
	}

	void OnInvoked(string message)
	{
		_time = Time.time;
		label.text = message;
	}
}
