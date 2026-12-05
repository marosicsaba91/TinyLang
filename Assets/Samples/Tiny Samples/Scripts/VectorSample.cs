using UnityEngine;

namespace Tiny.Samples
{
	/// <summary>Vector2 / Vector3 values: literals, X / Y / Z and vector math. Moves this object every frame.</summary>
	public class VectorSample : MonoBehaviour
	{
		public UniMethod<UniLang, float, Vector3> path;

		void Update() => transform.position = path.Run(Time.time, this);
	}
}
