using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>One ball, one TinyUnityObservable: it recomputes whenever a linked UI item changes, and its outputs set the ball's size, color (on a runtime copy of its material) and message.</summary>
public class ObservableBall : MonoBehaviour
{
	[SerializeField] Transform ball;
	[SerializeField] Text label;
	[SerializeField] TinyUnityObservable<SampleLang, (float size, Color color, string message)> observable;

	Material _material;
	Vector3 _size;

	void Awake()
	{
		Renderer ballRenderer = ball.GetComponent<Renderer>();
		_material = new Material(ballRenderer.sharedMaterial);
		ballRenderer.sharedMaterial = _material;
		_size = ball.localScale;
	}

	void OnDestroy() => Destroy(_material);

	void OnEnable()
	{
		observable.OnChanged += Show;
		Show(observable.Value);
	}

	void OnDisable() => observable.OnChanged -= Show;

	void Show((float size, Color color, string message) value)
	{
		(float size, Color color, string message) = value;
		ball.localScale = _size * size;
		_material.color = color;
		label.text = message;
	}
}
