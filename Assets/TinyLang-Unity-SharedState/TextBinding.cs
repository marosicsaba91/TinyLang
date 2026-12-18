using UnityEngine;
using UnityEngine.UI;

namespace SharedState;

/// <summary>Shows a state in the Text, of any type: numbers in their format.</summary>
[RequireComponent(typeof(Text))]
public class TextBinding : MonoBehaviour
{
	[SerializeField] UniRef<IBoxedState> state;
	Text text;

	void Awake()
	{
		text = GetComponent<Text>();
		Show();
		state.Interface.OnChanged += Show;
	}

	void OnDestroy() => state.Interface.OnChanged -= Show;

	void Show() => text.text = state.Interface.ToDisplayString();
}
