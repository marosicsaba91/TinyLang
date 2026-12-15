using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

public class EventBall : MonoBehaviour
{
	[SerializeField] GameObject scaledObject;
	[SerializeField] Text label;
	[SerializeField] TinyUnityEvent<SampleLang, string> onEvent;
 
	Vector3 _size;
	float _time = -10;
	
	void OnEnable() => onEvent.Invoked += OnInvoked;
	void OnDisable() => onEvent.Invoked -= OnInvoked;

	void Awake()
	{
		_size = scaledObject.transform.localScale;
		onEvent.StartBroadcast(this);
	}
	
	void Update()
	{
		float since = Time.time - _time;
		float pop = Mathf.Max(0, 1 - since * 2);
		scaledObject.transform.localScale = _size * (1 + 0.5f * pop);
		Color color = label.color;
		color.a = Mathf.Clamp01(2 - since);
		label.color = color;
	}

	void OnInvoked(string message)
	{
		_time = Time.time;
		label.text = message;
	}
}