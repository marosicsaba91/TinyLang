using UnityEngine;

namespace Tiny.Samples;

/// <summary>Turns the object around its up axis.</summary>
public class Spin : MonoBehaviour
{
	public float degreesPerSecond = 120;

	void Update() => transform.Rotate(0, degreesPerSecond * Time.deltaTime, 0);
}
