using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>A button for each child of examples: pressing it activates that example only.</summary>
public class SampleMenu : MonoBehaviour
{
	[SerializeField] Transform examples;
	[SerializeField] Button buttonTemplate;
	[SerializeField] Color selectedColor = new(1f, 0.8f, 0.35f);

	Button[] _buttons;

	void Start()
	{
		_buttons = new Button[examples.childCount];
		for (int i = 0; i < _buttons.Length; i++)
		{
			int index = i;
			Button button = Instantiate(buttonTemplate, buttonTemplate.transform.parent);
			button.gameObject.SetActive(true);
			button.GetComponentInChildren<Text>().text = examples.GetChild(i).name;
			button.onClick.AddListener(() => Select(index));
			_buttons[i] = button;
		}
		Select(0);
	}

	void Select(int index)
	{
		for (int i = 0; i < _buttons.Length; i++)
		{
			examples.GetChild(i).gameObject.SetActive(i == index);
			_buttons[i].image.color = i == index ? selectedColor : Color.white;
		}
	}
}
