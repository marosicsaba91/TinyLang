using System.Collections.Generic;
using SharedState;
using UnityEngine;

namespace Tiny.Samples;

/// <summary>One ball, one path script: the head goes where the path is now, the trail where it was earlier. The slider sets the trail's length, the curve the size of its points.</summary>
public class SnakeBall : MonoBehaviour
{
	[SerializeField] Transform ball;
	[SerializeField] SliderState length;
	[SerializeField] float spacing = 0.06f;
	[SerializeField] float pixelsPerUnit = 72;
	[SerializeField] AnimationCurve trailSize = AnimationCurve.EaseInOut(0, 0.8f, 1, 0.1f);
	[SerializeField] TinyUnityMethod<SampleLang, float, Vector3> path;

	readonly List<Transform> _trail = new();
	Vector3 _origin;

	void Awake() => _origin = ball.localPosition;

	void Update()
	{
		int count = Mathf.RoundToInt(length.Value);
		ball.localPosition = At(Time.time);
		while (_trail.Count < count)
			_trail.Add(NewTrailPoint());
		for (int i = 0; i < _trail.Count; i++)
		{
			Transform point = _trail[i];
			point.gameObject.SetActive(i < count);
			if (i >= count) continue;
			point.localPosition = At(Time.time - (i + 1) * spacing) + Vector3.forward * 10;
			point.localScale = ball.localScale * trailSize.Evaluate((i + 1f) / count);
		}
	}

	Vector3 At(float time) => _origin + path.Run(time, this) * pixelsPerUnit;

	Transform NewTrailPoint()
	{
		GameObject point = GameObject.CreatePrimitive(PrimitiveType.Sphere);
		Destroy(point.GetComponent<Collider>());
		point.name = ball.name + " Trail";
		point.GetComponent<Renderer>().sharedMaterial = ball.GetComponent<Renderer>().sharedMaterial;
		point.transform.SetParent(ball.parent, false);
		return point.transform;
	}
}
