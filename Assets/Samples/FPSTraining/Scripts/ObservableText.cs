using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>Shows the script's text in the Text: it runs again whenever one of its links changes.</summary>
[RequireComponent(typeof(Text))]
public class ObservableText : MonoBehaviour
{
	[SerializeField] TinyUnityObservable<TrainingLang, string> text;
	Text label;

	void Awake() => label = GetComponent<Text>();

	void OnEnable()
	{
		text.OnChanged += Show;
		Show();
	}

	void OnDisable() => text.OnChanged -= Show;

	void Show() => label.text = text.Value;
}
