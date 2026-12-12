using UnityEngine;

namespace Tiny.Samples;

public class ObservableSample : MonoBehaviour
{
	[SerializeField] TinyUnityObservable<SampleLang, bool> door;
	[SerializeField] Transform doorPanel;

	Vector3 _closedState;
	bool _isOpen;

	void Awake()
	{
		_closedState = doorPanel.localPosition;
		door.OnChanged += Report;
	}

	void Start() => _isOpen = door.Value;

	void Report() => _isOpen = door.Value;

	void OnDestroy() => door.OnChanged -= Report;

	void Update()
	{
		Vector3 target = _isOpen ? _closedState + Vector3.up * 3.5f : _closedState;
		doorPanel.localPosition = Vector3.MoveTowards(doorPanel.localPosition, target, 6 * Time.deltaTime);
	}
}
