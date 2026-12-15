using System.Diagnostics;
using UnityEngine;

namespace Tiny.Samples.FunctionPlotter;

public enum CSharpCurve { Helix, Flower, Crown, Wobble }

[RequireComponent(typeof(LineRenderer))]
public class CSharpCurvePlotter : MonoBehaviour
{
	[SerializeField] bool plotOnUpdate = false;
	[SerializeField] [Range(2, 5000)] int sampleCount = 1000;
	[SerializeField] CSharpCurve curve;

	LineRenderer _line;
	Vector3[] _points;

	readonly Stopwatch _stopwatch = new();
	public float LastMilliseconds { get; private set; }
	public int SampleCount => sampleCount;

	void OnValidate() => Plot();
	void Update()
	{
		if (plotOnUpdate)
			Plot();
	}

	public void Plot()
	{
		if (_points == null || _points.Length != sampleCount)
			_points = new Vector3[sampleCount];

		_stopwatch.Restart();
		for (int i = 0; i < sampleCount; i++)
		{
			float t = i / (sampleCount - 1f);
			_points[i] = Evaluate(t);
		}

		_stopwatch.Stop();
		LastMilliseconds = (float)_stopwatch.Elapsed.TotalMilliseconds;

		if (_line == null) _line = GetComponent<LineRenderer>();
		_line.useWorldSpace = false;
		_line.positionCount = sampleCount;
		_line.SetPositions(_points);
	}

	Vector3 Evaluate(float t) => curve switch
	{
		CSharpCurve.Helix => Helix(t),
		CSharpCurve.Flower => Flower(t),
		CSharpCurve.Crown => Crown(t),
		_ => Wobble(t),
	};

	static Vector3 Helix(float t)
	{
		float turnsBig = 3.5f;
		float turnsSmall = 80;
		float radiusBig = 2;
		float radiusSmall = 0.25f;

		float w = 2 * Mathf.PI * turnsBig;
		float a = w * t;
		float r = radiusBig;
		r *= Remap(Mathf.Sin(t * 5 + Time.time * 5), -1, 1, 0.5f, 1);
		float y = Mathf.LerpUnclamped(-3, 10, t);
		Vector3 pBig = new(r * Mathf.Cos(a), r * Mathf.Sin(a), y);

		float b = 2 * Mathf.PI * turnsSmall * t + Time.time * 10;
		float len = Mathf.Sqrt(36 + r * r * w * w);

		Vector3 normal = new(-Mathf.Cos(a), -Mathf.Sin(a), 0);
		Vector3 binormal = new(
			-6 * Mathf.Sin(a) / len,
			6 * Mathf.Cos(a) / len,
			-r * w / len);

		Vector3 pSmall =
			normal * (radiusSmall * Mathf.Cos(b)) +
			binormal * (radiusSmall * Mathf.Sin(b));

		return pBig + pSmall;
	}

	static Vector3 Flower(float t)
	{
		float radiusMin = 0.2f;
		float radiusMax = 1.5f;
		float curved = 1;
		float leaves = 5;

		float an = 2 * Mathf.PI * t;
		float leaveR = Mathf.Pow(Mathf.Abs(Mathf.Sin(an * leaves / 2)), 0.35f);
		float r = Mathf.LerpUnclamped(radiusMin, radiusMax, leaveR);

		float y =
			Mathf.Pow(leaveR, 1.8f) * curved *
			Remap(Mathf.Sin(Time.time * 3 + t * 10), -1, 1, 0.5f, 1);

		float x = r * Mathf.Cos(an);
		float z = r * Mathf.Sin(an);

		return new(x, y, z);
	}

	static Vector3 Crown(float t)
	{
		float turns = 10;
		float radius = 2;
		float a = 2 * Mathf.PI * t;

		float x = radius * Mathf.Cos(a);
		float y = Mathf.Sin(a * turns / 2) * 0.5f * Mathf.Sin(Time.time * 20 + t * 300) * 2;
		float z = radius * Mathf.Sin(a);

		return new(x, y, z);
	}

	static Vector3 Wobble(float t)
	{
		float a = 2 * Mathf.PI * t;
		float r = 2.5f + 0.5f * Mathf.Sin(6 * a + 3 * Time.time);
		float z = 0.8f * Mathf.Sin(4 * a - Time.time);
		return new(r * Mathf.Cos(a), r * Mathf.Sin(a), z);
	}

	static float Remap(float x, float fromMin, float fromMax, float toMin, float toMax) =>
		Mathf.LerpUnclamped(toMin, toMax, (x - fromMin) / (fromMax - fromMin));
}
