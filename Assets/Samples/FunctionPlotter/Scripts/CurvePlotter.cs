using System.Diagnostics;
using Tiny.Runtime;
using UnityEngine;

namespace Tiny.Samples.FunctionPlotter;

[RequireComponent(typeof(LineRenderer))]
public class CurvePlotter : MonoBehaviour
{
	[SerializeField] bool plotOnUpdate = false;
	[SerializeField] [Range(2, 5000)] int sampleCount = 1000;
	[SerializeField] TinyUnityMethod<PlotLang, float, Vector3> curve = new();

	LineRenderer _line;
	Vector3[] _points;

	readonly Stopwatch _stopwatch = new();
	public float LastMilliseconds { get; private set; }
	public int SampleCount => sampleCount;

	void OnValidate() => TryPlot();
	void Update()
	{
		if (plotOnUpdate)
			TryPlot();
	}

	public bool TryPlot()
	{
		LastMilliseconds = 0;

		CompiledScript script = curve.Method.GetCompiled();
		if (script == null) return false;

		if (_points == null || _points.Length != sampleCount)
			_points = new Vector3[sampleCount];

		_stopwatch.Restart();
		for (int i = 0; i < sampleCount; i++)
		{
			float t = i / (sampleCount - 1f);
			Vector3 point = curve.Run(t, this);
			_points[i] = point;
		}

		_stopwatch.Stop();
		LastMilliseconds = (float)_stopwatch.Elapsed.TotalMilliseconds;

		if (_line == null) _line = GetComponent<LineRenderer>();
		_line.useWorldSpace = false;
		_line.positionCount = sampleCount;
		_line.SetPositions(_points);
		return true;
	}

	public Vector3 Evaluate(float t, out Vector3 tangent)
	{
		CompiledScript script = curve.Method.GetCompiled();
		if (script == null)
		{
			tangent = Vector3.zero;
			return Vector3.zero;
		}

		const float epsilon = 0.0001f;
		tangent = curve.Run((t + epsilon) % 1, this) - curve.Run((t - epsilon) % 1, this);
		return curve.Run(t % 1, this);
	}
}