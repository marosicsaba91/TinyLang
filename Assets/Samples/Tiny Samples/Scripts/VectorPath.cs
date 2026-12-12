using System.Collections.Generic;
using UnityEngine;

namespace Tiny.Samples;

/// <summary>A ball on a path script, with trail points placed where the path was earlier.</summary>
public class VectorPath : MonoBehaviour
{
	[SerializeField] TinyUnityMethod<UniLang, float, Vector3> path;

	readonly List<Transform> _trail = new();

	public void Move(float time, int count, float spacing, AnimationCurve size)
	{
		transform.position = path.Run(time, this);
		while (_trail.Count < count)
			_trail.Add(NewTrailPoint());
		for (int i = 0; i < _trail.Count; i++)
		{
			Transform point = _trail[i];
			point.gameObject.SetActive(i < count);
			if (i >= count) continue;
			point.position = path.Run(time - (i + 1) * spacing, this) + Vector3.forward * 0.5f;
			point.localScale = transform.localScale * size.Evaluate((i + 1f) / count);
		}
	}

	Transform NewTrailPoint()
	{
		GameObject point = GameObject.CreatePrimitive(PrimitiveType.Sphere);
		Destroy(point.GetComponent<Collider>());
		point.name = name + " Trail";
		point.GetComponent<Renderer>().sharedMaterial = GetComponent<Renderer>().sharedMaterial;
		point.transform.SetParent(transform.parent, false);
		return point.transform;
	}
}
