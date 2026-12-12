using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>A TinyUnityObservable: a value computed from its links, run again when one of them changes. Flip the levers to open the door.</summary>
public class ObservableSample : MonoBehaviour
{
	public TinyUnityObservable<SampleLang, (bool open, string text)> door;
	public Transform doorPanel;
	public Text status;

	Vector3 _closed;
	bool _open;

	void Awake() => _closed = doorPanel.localPosition;

	void OnEnable()
	{
		door.OnChanged += Report;
		Report();
	}

	void OnDisable() => door.OnChanged -= Report;

	void Update()
	{
		Vector3 target = _open ? _closed + Vector3.up * 3.5f : _closed;
		doorPanel.localPosition = Vector3.MoveTowards(doorPanel.localPosition, target, 6 * Time.deltaTime);
	}

	void Report()
	{
		(bool open, string text) = door.Value;
		_open = open;
		status.text = "Door: " + text;
	}
}
