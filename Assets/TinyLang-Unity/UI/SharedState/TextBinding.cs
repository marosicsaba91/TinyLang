using UnityEngine;
using UnityEngine.UI;

namespace Tiny;

/// <summary>Shows a state in the Text, of any type: numbers in their format.</summary>
[RequireComponent(typeof(Text))]
public class TextBinding : MonoBehaviour
{
	[SerializeField, Implements(typeof(IBoxedState))] Object state;
	IBoxedState _state;
	Text text;

	void Awake()
	{
		text = GetComponent<Text>();
		_state = (IBoxedState)state;
		Show();
		_state.OnChanged += Show;
	}

	void OnDestroy() => _state.OnChanged -= Show;

	void Show() => text.text = _state.ToDisplayString();
}
