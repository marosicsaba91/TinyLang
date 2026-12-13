using SharedState;
using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>One number in, three results out: size, color and text. The color goes to a runtime copy of the ball's material, never to the asset.</summary>
public class ScoreDisplay : MonoBehaviour
{
	[SerializeField] Renderer ball;
	[SerializeField] Text label;
	[SerializeField] SliderState score;
	[SerializeField] TinyUnityMethod<SampleLang, float, (float size, Color color, string text)> grade;

	Material _material;
	Vector3 _size;

	void Awake()
	{
		_material = new Material(ball.sharedMaterial);
		ball.sharedMaterial = _material;
		_size = ball.transform.localScale;
	}

	void OnDestroy() => Destroy(_material);

	void OnEnable()
	{
		score.OnChanged += Show;
		Show();
	}

	void OnDisable() => score.OnChanged -= Show;

	void Show()
	{
		(float size, Color color, string text) = grade.Run(score.Value, this);
		ball.transform.localScale = _size * size;
		_material.color = color;
		label.text = text;
	}
}
