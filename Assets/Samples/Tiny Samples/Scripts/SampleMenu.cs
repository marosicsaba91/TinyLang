using System.Collections.Generic;
using System.Reflection;
using Tiny.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>
/// The sidebar, in uGUI: − and + buttons in the header row that scale the sidebar only, a dropdown of the examples (picking one
/// activates it only), a dropdown of the picked example's Tiny scripts and a read-only view of the picked script.
/// Its right edge (the handle) drags to resize it; the examples' Panels and the camera follow its width.
/// </summary>
public class SampleMenu : MonoBehaviour
{
	[SerializeField] Transform examples;
	[SerializeField] Camera sceneCamera;
	[SerializeField] CanvasScaler scaler;
	[SerializeField] RectTransform sidebar;
	[SerializeField] RectTransform handle;
	[SerializeField] Button smaller;
	[SerializeField] Button larger;
	[SerializeField] Dropdown sampleDropdown;
	[SerializeField] Dropdown scriptDropdown;
	[SerializeField] TinyScriptView scriptView;
	[SerializeField] float width = 420;
	[SerializeField] Vector2 widthRange = new(220, 1000);
	[SerializeField] float scaleStep = 0.1f;
	[SerializeField] Vector2 scaleRange = new(0.5f, 2);

	readonly List<(RectTransform rect, Canvas canvas)> _panels = new();
	readonly List<(MonoBehaviour owner, FieldInfo field)> _scripts = new();
	readonly Vector3[] _handleCorners = new Vector3[4];

	void Awake()
	{
		foreach (RectTransform rect in examples.GetComponentsInChildren<RectTransform>(true))
			if (rect.name == "Panel") _panels.Add((rect, rect.GetComponentInParent<Canvas>(true).rootCanvas));

		smaller.onClick.AddListener(() => Scale(-scaleStep));
		larger.onClick.AddListener(() => Scale(scaleStep));

		EventTrigger.Entry drag = new() { eventID = EventTriggerType.Drag };
		drag.callback.AddListener(e => Resize(((PointerEventData)e).delta.x / scaler.scaleFactor));
		handle.gameObject.AddComponent<EventTrigger>().triggers.Add(drag);
		Resize(0);

		List<string> names = new();
		foreach (Transform example in examples) names.Add(example.name);
		sampleDropdown.ClearOptions();
		sampleDropdown.AddOptions(names);
		sampleDropdown.onValueChanged.AddListener(SelectSample);
		scriptDropdown.onValueChanged.AddListener(SelectScript);
		SelectSample(sampleDropdown.value);
	}

	void Scale(float step) => scaler.scaleFactor = Mathf.Clamp(scaler.scaleFactor + step, scaleRange.x, scaleRange.y);

	void Resize(float delta)
	{
		width = Mathf.Clamp(width + delta, widthRange.x, widthRange.y);
		sidebar.sizeDelta = new Vector2(width, sidebar.sizeDelta.y);
	}

	// Every frame, as the sidebar's width, the UI scale and the screen can change.
	void LateUpdate()
	{
		handle.GetWorldCorners(_handleCorners);
		float screenWidth = _handleCorners[2].x;
		foreach ((RectTransform rect, Canvas canvas) in _panels)
			rect.offsetMin = new Vector2(screenWidth / canvas.scaleFactor, rect.offsetMin.y);

		float worldPerPixel = 2 * sceneCamera.orthographicSize / Screen.height;
		Vector3 position = sceneCamera.transform.position;
		sceneCamera.transform.position = new Vector3(-screenWidth / 2 * worldPerPixel, position.y, position.z);
	}

	void SelectSample(int index)
	{
		for (int i = 0; i < examples.childCount; i++)
			examples.GetChild(i).gameObject.SetActive(i == index);

		_scripts.Clear();
		foreach (MonoBehaviour owner in examples.GetChild(index).GetComponentsInChildren<MonoBehaviour>(true))
		foreach (FieldInfo field in owner.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
			if (typeof(TinyUnityScript).IsAssignableFrom(field.FieldType))
				_scripts.Add((owner, field));

		List<string> names = new();
		foreach ((MonoBehaviour owner, FieldInfo field) in _scripts) names.Add($"{owner.name}: {field.Name}");
		scriptDropdown.ClearOptions();
		scriptDropdown.AddOptions(names);
		scriptDropdown.SetValueWithoutNotify(0);
		SelectScript(0);
	}

	void SelectScript(int index)
	{
		scriptView.gameObject.SetActive(index < _scripts.Count);
		if (index >= _scripts.Count) return;
		(MonoBehaviour owner, FieldInfo field) = _scripts[index];
		scriptView.Script = (TinyUnityScript)field.GetValue(owner);
	}
}
