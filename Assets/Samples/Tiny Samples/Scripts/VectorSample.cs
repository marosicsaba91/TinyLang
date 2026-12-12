using SharedState;
using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>Vector2 / Vector3 values: literals, x / y / z and vector math. Every ball follows its own path script, the sliders set how many trail points follow it and how far apart in time.</summary>
public class VectorSample : MonoBehaviour
{
	[SerializeField] VectorPath[] paths;
	[SerializeField] SliderState trailCount;
	[SerializeField] SliderState spacing;
	[SerializeField] Text countLabel;
	[SerializeField] Text spacingLabel;
	[SerializeField] AnimationCurve trailSize = AnimationCurve.EaseInOut(0, 0.8f, 1, 0.1f);

	void Update()
	{
		int count = Mathf.RoundToInt(trailCount.Value);
		countLabel.text = $"Trail points: {count}";
		spacingLabel.text = $"Spacing: {spacing.Value:0.00} s";
		foreach (VectorPath path in paths)
			path.Move(Time.time, count, spacing.Value, trailSize);
	}
}
