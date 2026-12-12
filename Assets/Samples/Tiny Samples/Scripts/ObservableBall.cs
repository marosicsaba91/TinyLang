using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>One ball, one TinyUnityObservable: it recomputes whenever a linked UI item changes, and its outputs set the ball's size, color and message.</summary>
public class ObservableBall : MonoBehaviour
{
	[SerializeField] Transform ball;
	[SerializeField] Text label;
	[SerializeField] TinyUnityObservable<SampleLang, (float size, Color color, string message)> observable;

	Renderer _renderer;
	Vector3 _size;

	void Awake()
	{
		_renderer = ball.GetComponent<Renderer>();
		_size = ball.localScale;
	}

	void OnEnable()
	{
		observable.OnChanged += Show;
		Show();
	}

	void OnDisable() => observable.OnChanged -= Show;

	void Show()
	{
		(float size, Color color, string message) = observable.Value;
		ball.localScale = _size * size;
		_renderer.material.color = color;
		label.text = message;
	}
}
