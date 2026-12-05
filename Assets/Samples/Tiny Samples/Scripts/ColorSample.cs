using UnityEngine;

namespace Tiny.Samples
{
	/// <summary>A value type registered by the language (Color in SampleLang). Tints the camera's background.</summary>
	[RequireComponent(typeof(Camera))]
	public class ColorSample : MonoBehaviour
	{
		public UniMethod<SampleLang, float, Color> sky;

		Camera _camera;

		void Awake() => _camera = GetComponent<Camera>();

		void Update() => _camera.backgroundColor = sky.Run(Time.time, this);
	}
}
