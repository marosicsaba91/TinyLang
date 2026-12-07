using UnityEngine;
using UnityEngine.UI;
using SharedState;

namespace Tiny.Samples;

/// <summary>Shows a string state in the Text.</summary>
[RequireComponent(typeof(Text))]
public class TextBinding : MonoBehaviour
{
	[SerializeField] UniRef<IStringState> state;
	Text text;

	void Awake()
	{
		text = GetComponent<Text>();
		Show();
		state.Interface.Changed += Show;
	}

	void OnDestroy() => state.Interface.Changed -= Show;

	void Show() => text.text = state.Interface.Value;
}
