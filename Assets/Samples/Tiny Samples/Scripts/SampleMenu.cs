using System.Collections.Generic;
using System.Reflection;
using Tiny.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tiny.Samples;

/// <summary>
/// The sidebar, in UI Toolkit: − and + buttons in the header row that scale the sidebar only, a dropdown of the examples (picking one
/// activates it only), a dropdown of the picked example's Tiny scripts and the in-game editor of the picked script.
/// Its right edge drags to resize it; the examples' Panels and the camera follow its width.
/// </summary>
public class SampleMenu : MonoBehaviour
{
	[SerializeField] UIDocument document;
	[SerializeField] Transform examples;
	[SerializeField] Camera sceneCamera;
	[SerializeField] Font codeFont;
	[SerializeField] float width = 420;
	[SerializeField] Vector2 widthRange = new(220, 1000);
	[SerializeField] float scaleStep = 0.1f;
	[SerializeField] Vector2 scaleRange = new(0.5f, 2);

	readonly List<(RectTransform rect, Canvas canvas)> _panels = new();
	readonly List<(MonoBehaviour owner, FieldInfo field)> _scripts = new();
	PanelSettings _panelSettings;
	VisualElement _sidebar, _handle, _editorHost;
	DropdownField _scriptField;
	int _sample, _script;

	void Awake()
	{
		_panelSettings = Instantiate(document.panelSettings);
		document.panelSettings = _panelSettings;
		foreach (RectTransform rect in examples.GetComponentsInChildren<RectTransform>(true))
			if (rect.name == "Panel") _panels.Add((rect, rect.GetComponentInParent<Canvas>(true).rootCanvas));
	}

	void OnDestroy() => Destroy(_panelSettings);

	void Build(VisualElement root)
	{
		root.Clear();
		root.style.flexDirection = FlexDirection.Row;
		root.pickingMode = PickingMode.Ignore;

		_sidebar = new VisualElement();
		_sidebar.style.width = width;
		_sidebar.style.paddingTop = _sidebar.style.paddingLeft = _sidebar.style.paddingRight = _sidebar.style.paddingBottom = 8;
		_sidebar.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f);
		root.Add(_sidebar);

		VisualElement headerRow = new();
		headerRow.style.flexDirection = FlexDirection.Row;
		headerRow.style.alignItems = Align.Center;
		headerRow.style.marginBottom = 8;
		Label header = new("Tiny Samples");
		header.style.flexGrow = 1;
		header.style.fontSize = 20;
		header.style.unityFontStyleAndWeight = FontStyle.Bold;
		header.style.color = Color.white;
		headerRow.Add(header);
		headerRow.Add(ScaleButton("−", -scaleStep));
		headerRow.Add(ScaleButton("+", scaleStep));
		_sidebar.Add(headerRow);

		List<string> names = new();
		foreach (Transform example in examples) names.Add(example.name);
		DropdownField sampleField = new("Sample", names, _sample);
		sampleField.RegisterValueChangedCallback(_ => SelectSample(sampleField.index));
		sampleField.labelElement.style.color = Color.white;
		_sidebar.Add(sampleField);

		_scriptField = new DropdownField("Script");
		_scriptField.RegisterValueChangedCallback(_ => SelectScript(_scriptField.index));
		_scriptField.labelElement.style.color = Color.white;
		_sidebar.Add(_scriptField);

		_editorHost = new VisualElement();
		_editorHost.style.flexGrow = 1;
		_editorHost.style.marginTop = 8;
		_sidebar.Add(_editorHost);

		_handle = new VisualElement();
		_handle.style.width = 6;
		_handle.style.backgroundColor = new Color(0.3f, 0.3f, 0.3f);
		_handle.RegisterCallback<PointerDownEvent>(e => _handle.CapturePointer(e.pointerId));
		_handle.RegisterCallback<PointerMoveEvent>(e =>
		{
			if (!_handle.HasPointerCapture(e.pointerId)) return;
			width = Mathf.Clamp(width + e.deltaPosition.x, widthRange.x, widthRange.y);
			_sidebar.style.width = width;
		});
		_handle.RegisterCallback<PointerUpEvent>(e => _handle.ReleasePointer(e.pointerId));
		root.Add(_handle);

		SelectSample(_sample, _script);
	}

	Button ScaleButton(string text, float step)
	{
		Button button = new(() => _panelSettings.scale = Mathf.Clamp(_panelSettings.scale + step, scaleRange.x, scaleRange.y)) { text = text };
		button.style.width = 28;
		return button;
	}

	// Every frame, as the sidebar's width, the UI scale and the screen can change.
	void LateUpdate()
	{
		// The document gives a fresh, empty root when it reloads (an Undo in the Editor does it): build the sidebar again.
		if (_sidebar?.panel == null && document.rootVisualElement != null) Build(document.rootVisualElement);
		if (_handle == null || float.IsNaN(_handle.worldBound.xMax)) return;
		float screenWidth = _handle.worldBound.xMax * _panelSettings.scale;
		foreach ((RectTransform rect, Canvas canvas) in _panels)
			rect.offsetMin = new Vector2(screenWidth / canvas.scaleFactor, rect.offsetMin.y);

		float worldPerPixel = 2 * sceneCamera.orthographicSize / Screen.height;
		Vector3 position = sceneCamera.transform.position;
		sceneCamera.transform.position = new Vector3(-screenWidth / 2 * worldPerPixel, position.y, position.z);
	}

	void SelectSample(int index, int script = 0)
	{
		_sample = index;
		for (int i = 0; i < examples.childCount; i++)
			examples.GetChild(i).gameObject.SetActive(i == index);

		_scripts.Clear();
		foreach (MonoBehaviour owner in examples.GetChild(index).GetComponentsInChildren<MonoBehaviour>(true))
		foreach (FieldInfo field in owner.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
			if (typeof(TinyUnityScript).IsAssignableFrom(field.FieldType))
				_scripts.Add((owner, field));

		List<string> names = new();
		foreach ((MonoBehaviour owner, FieldInfo field) in _scripts) names.Add($"{owner.name}: {field.Name}");
		_scriptField.choices = names;
		_scriptField.index = -1;
		if (names.Count > 0) _scriptField.index = Mathf.Min(script, names.Count - 1);
		else SelectScript(-1);
	}

	void SelectScript(int index)
	{
		_editorHost.Clear();
		if (index < 0) return;
		_script = index;
		(MonoBehaviour owner, FieldInfo field) = _scripts[index];
		_editorHost.Add(new TinyScriptView((TinyUnityScript)field.GetValue(owner), codeFont));
	}
}
