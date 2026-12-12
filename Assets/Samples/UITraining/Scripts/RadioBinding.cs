using System;
using UnityEngine;
using UnityEngine.UI;
using SharedState;

namespace Tiny.Samples;

/// <summary>A radio group: the int state is the index of the option that is on, -1 for none.</summary>
public class RadioBinding : MonoBehaviour
{
	[SerializeField] UniRef<IIntState> state;
	public Toggle[] options;

	void Awake()
	{
		for (int i = 0; i < options.Length; i++)
		{
			int index = i;
			options[i].onValueChanged.AddListener(on => state.Interface.Value = on ? index : -1);
		}
		state.Interface.Value = Array.FindIndex(options, o => o.isOn);
		state.Interface.OnChanged += Show;
	}

	void OnDestroy() => state.Interface.OnChanged -= Show;

	void Show()
	{
		int selected = state.Interface.Value;
		for (int i = 0; i < options.Length; i++) options[i].SetIsOnWithoutNotify(i == selected);
	}
}
