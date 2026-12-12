using UnityEngine;

namespace Tiny.Samples;

public class EventSample : MonoBehaviour
{
	[SerializeField] TinyUnityEvent<SampleLang> leverMoved;
	[SerializeField] Transform bell;

	float _leverTime = -10;
	float _nextPoint;

	void OnEnable() => leverMoved.Invoked += OnLeverMoved;

	void OnDisable() => leverMoved.Invoked -= OnLeverMoved;

	void Update()
	{
		bell.localScale = Vector3.one * (1 + Pop(_leverTime));
	}

	static float Pop(float since) => Mathf.Max(0, 1 - (Time.time - since) * 2);

	void OnLeverMoved() => _leverTime = Time.time;
}
