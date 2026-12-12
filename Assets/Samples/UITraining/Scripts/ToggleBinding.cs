using UnityEngine;
using UnityEngine.UI;
using SharedState;

namespace Tiny.Samples;

/// <summary>Keeps the Toggle and a bool state in sync, both ways.</summary>
[RequireComponent(typeof(Toggle))]
public class ToggleBinding : MonoBehaviour
{
	[SerializeField] UniRef<IBoolState> state;
	Toggle toggle;

	void Awake()
	{
		toggle = GetComponent<Toggle>();
		state.Interface.Value = toggle.isOn;
		toggle.onValueChanged.AddListener(on => state.Interface.Value = on);
		state.Interface.OnChanged += Show;
	}

	void OnDestroy() => state.Interface.OnChanged -= Show;

	void Show() => toggle.SetIsOnWithoutNotify(state.Interface.Value);
}
