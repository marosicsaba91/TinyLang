using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>Sorts items drawn as vertical lines. Each algorithm is a Tiny method that does one step per call.</summary>
public class Sorting : MonoBehaviour
{
	[SerializeField] RectTransform area;
	[SerializeField] Slider itemCount;
	[SerializeField] SliderValueText speed;
	[SerializeField] Dropdown algorithm;
	[SerializeField] Button solve;
	[SerializeField] Button shuffle;
	[SerializeField] Text status;
	[SerializeField] Color lineColor = new(0.85f, 0.85f, 0.85f);
	[SerializeField] Color markColor = new(1, 0.35f, 0.25f);
	[SerializeField] Color doneColor = new(0.4f, 1, 0.5f);
	[SerializeField] int maxStepsPerFrame = 1000;
	[SerializeField] TinyUnityMethod<SampleLang, SortState, bool> bubbleSort;
	[SerializeField] TinyUnityMethod<SampleLang, SortState, bool> insertionSort;
	[SerializeField] TinyUnityMethod<SampleLang, SortState, bool> selectionSort;

	readonly SortState _state = new();
	readonly List<Image> _lines = new();
	TMP_Text _solveLabel;
	bool _solving, _done;
	int _steps;
	float _time;

	TinyUnityMethod<SampleLang, SortState, bool> Step => algorithm.value switch
	{
		0 => bubbleSort,
		1 => insertionSort,
		_ => selectionSort,
	};

	void Awake()
	{
		_solveLabel = solve.GetComponentInChildren<TMP_Text>();
		itemCount.onValueChanged.AddListener(_ => Shuffle());
		algorithm.onValueChanged.AddListener(_ => Restart());
		solve.onClick.AddListener(() => SetSolving(!_solving));
		shuffle.onClick.AddListener(Shuffle);
		Shuffle();
	}

	void OnDisable() => SetSolving(false);

	void Update()
	{
		if (!_solving) return;
		_time += Time.deltaTime;
		float stepTime = 1 / speed.Value;
		for (int n = 0; n < maxStepsPerFrame && _time >= stepTime && !_done; n++)
		{
			_time -= stepTime;
			_done = Step.Run(_state, this);
			_steps++;
		}
		if (_done) SetSolving(false);
		Draw();
	}

	void Shuffle()
	{
		List<int> items = _state.Items;
		items.Clear();
		int count = (int)itemCount.value;
		for (int i = 1; i <= count; i++) items.Add(i);
		for (int i = count - 1; i > 0; i--)
		{
			int j = Random.Range(0, i + 1);
			(items[i], items[j]) = (items[j], items[i]);
		}
		Restart();
	}

	void Restart()
	{
		SetSolving(false);
		_state.Restart();
		_done = false;
		_steps = 0;
		Draw();
	}

	void SetSolving(bool solving)
	{
		_solving = solving && !_done;
		_time = 0;
		_solveLabel.text = _solving ? "Stop" : "Solve";
	}

	void Draw()
	{
		List<int> items = _state.Items;
		while (_lines.Count < items.Count) _lines.Add(NewLine());
		Rect rect = area.rect;
		float width = rect.width / items.Count;
		for (int i = 0; i < _lines.Count; i++)
		{
			Image line = _lines[i];
			bool shown = i < items.Count;
			line.gameObject.SetActive(shown);
			if (!shown) continue;
			line.rectTransform.anchoredPosition = new Vector2(i * width, 0);
			line.rectTransform.sizeDelta = new Vector2(Mathf.Max(1, width - 1), rect.height * items[i] / items.Count);
			line.color = _done ? doneColor : i == _state.J && _steps > 0 ? markColor : lineColor;
		}
		status.text = _done ? $"Sorted in {_steps} steps" : $"Steps: {_steps}";
	}

	Image NewLine()
	{
		GameObject go = new("Line", typeof(RectTransform), typeof(Image));
		RectTransform rt = (RectTransform)go.transform;
		rt.SetParent(area, false);
		rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.zero;
		return go.GetComponent<Image>();
	}
}
