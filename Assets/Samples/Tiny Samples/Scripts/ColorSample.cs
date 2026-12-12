using UnityEngine;

namespace Tiny.Samples;

/// <summary>A value type registered by the language (Color in SampleLang): the script tints the camera's background.</summary>
public class ColorSample : MonoBehaviour
{
	public TinyUnityMethod<SampleLang, float, Color> sky;
	public Camera targetCamera;

	Color _original;

	void OnEnable() => _original = targetCamera.backgroundColor;

	void OnDisable() => targetCamera.backgroundColor = _original;

	void Update() => targetCamera.backgroundColor = sky.Run(Time.time, this);
}
