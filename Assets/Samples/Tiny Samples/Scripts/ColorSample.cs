using UnityEngine;

namespace Tiny.Samples;

/// <summary>A value type registered by the language (Color in SampleLang): the script tints the camera's background.</summary>
public class ColorSample : MonoBehaviour
{
	[SerializeField] TinyUnityMethod<SampleLang, float, Color> sky;
	[SerializeField] Camera targetCamera;

	Color _original;

	void OnEnable() => _original = targetCamera.backgroundColor;

	void OnDisable() => targetCamera.backgroundColor = _original;

	void Update() => targetCamera.backgroundColor = sky.Run(Time.time, this);
}
