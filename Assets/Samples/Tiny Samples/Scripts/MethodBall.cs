using SharedState;
using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>One ball, one TinyUnityMethod: the slider's value goes in, the outputs set the ball's size, color and message. Runs when the slider moves or the button is pressed.</summary>
public class MethodBall : MonoBehaviour
{
	[SerializeField] Transform ball;
	[SerializeField] Text label;
	[SerializeField] SliderState input;
	[SerializeField] ButtonEvent run;
	[SerializeField] TinyUnityMethod<SampleLang, float, (float size, Color color, string message)> method;

	Renderer _renderer;
	Vector3 _size;

	void Awake()
	{
		_renderer = ball.GetComponent<Renderer>();
		_size = ball.localScale;
	}

	void OnEnable()
	{
		input.OnChanged += Run;
		if (run) run.Raised += Run;
		Run();
	}

	void OnDisable()
	{
		input.OnChanged -= Run;
		if (run) run.Raised -= Run;
	}

	void Run()
	{
		(float size, Color color, string message) = method.Run(input.Value, this);
		ball.localScale = _size * size;
		_renderer.material.color = color;
		label.text = message;
	}
}
