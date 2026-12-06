using UnityEngine;
using UnityEngine.UI;
using SharedState;

namespace Tiny.Samples;

/// <summary>Keeps the Toggle and a bool state in sync, both ways.</summary>
[RequireComponent(typeof(Toggle))]
public class ToggleBinding : MonoBehaviour
{
	[SerializeField] UniRef<IBoolState> state;

	void Awake()
	{
		Toggle toggle = GetComponent<Toggle>();
		IBoolState state = this.state.Interface;
		state.Value = toggle.isOn;
		toggle.onValueChanged.AddListener(on => state.Value = on);
		state.Changed += () => toggle.SetIsOnWithoutNotify(state.Value);
	}
}
