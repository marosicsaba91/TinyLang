using UnityEngine;
using UnityEngine.UI;
using SharedState;

namespace Tiny.Samples;

/// <summary>Shows a string state in the Text.</summary>
[RequireComponent(typeof(Text))]
public class TextBinding : MonoBehaviour
{
	[SerializeField] UniRef<IStringState> state;

	void Awake()
	{
		Text text = GetComponent<Text>();
		IStringState state = this.state.Interface;
		text.text = state.Value;
		state.Changed += () => text.text = state.Value;
	}
}
