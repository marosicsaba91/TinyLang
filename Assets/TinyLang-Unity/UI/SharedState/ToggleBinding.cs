using UnityEngine;
using UnityEngine.UI;

namespace Tiny;

/// <summary>Keeps the Toggle and a bool state in sync, both ways.</summary>
[RequireComponent(typeof(Toggle))]
public class ToggleBinding : MonoBehaviour
{
	[SerializeField, Implements(typeof(IState<bool>))] Object state;
	IState<bool> _state;
	Toggle toggle;

	void Awake()
	{
		toggle = GetComponent<Toggle>();
		_state = (IState<bool>)state;
		_state.Value = toggle.isOn;
		toggle.onValueChanged.AddListener(on => _state.Value = on);
		_state.OnChanged += Show;
	}

	void OnDestroy() => _state.OnChanged -= Show;

	void Show() => toggle.SetIsOnWithoutNotify(_state.Value);
}
