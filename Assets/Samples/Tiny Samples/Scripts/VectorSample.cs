using UnityEngine;

namespace Tiny.Samples;

/// <summary>Vector2 / Vector3 values: literals, x / y / z and vector math. The ball follows the path, the trail shows where it was.</summary>
public class VectorSample : MonoBehaviour
{
	[SerializeField] TinyUnityMethod<UniLang, float, Vector3> path;
	[SerializeField] Transform ball;
	[SerializeField] Transform[] trail;

	void Update()
	{
		ball.position = path.Run(Time.time, this);
		for (int i = 0; i < trail.Length; i++)
			trail[i].position = path.Run(Time.time - (i + 1) * 0.1f, this);
	}
}
