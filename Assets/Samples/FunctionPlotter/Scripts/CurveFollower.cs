using UnityEngine;

namespace Tiny.Samples.FunctionPlotter;

public class CurveFollower : MonoBehaviour
{
	[SerializeField] CurvePlotter plotter;
	[Range(0, 10)] public float speed = 0.1f;
	[SerializeField] bool faceTangent = true;

	float _distance;

	void Update()
	{
		if (plotter == null) return;

		_distance += Time.deltaTime * speed;
			
		Vector3 local = plotter.Evaluate(_distance, out Vector3 tangent);

		Transform space = plotter.transform;
		transform.position = space.TransformPoint(local);
		if (faceTangent && tangent != Vector3.zero)
			transform.rotation = Quaternion.LookRotation(space.TransformDirection(tangent));
	}
}