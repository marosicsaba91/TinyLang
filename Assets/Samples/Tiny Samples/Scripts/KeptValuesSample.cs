using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>Variables keep their values from one run to the next: the average line follows every new dot. Each round starts with ResetAndRun.</summary>
public class KeptValuesSample : MonoBehaviour
{
	public TinyUnityMethod<UniLang, float, float> average;
	public Transform dot;
	public Transform averageLine;
	public Text info;
	public int perRound = 20;

	readonly List<Transform> _dots = new();
	float _next;

	void Update()
	{
		if (Time.time < _next) return;
		_next = Time.time + 0.5f;
		if (_dots.Count == perRound)
		{
			foreach (Transform d in _dots) Destroy(d.gameObject);
			_dots.Clear();
		}
		float value = Mathf.Round(Random.Range(0f, 6f) * 10) / 10;
		float avg = _dots.Count == 0 ? average.ResetAndRun(value, this) : average.Run(value, this);
		Transform added = Instantiate(dot, dot.parent);
		added.gameObject.SetActive(true);
		added.localPosition = new Vector3(-6 + _dots.Count * 0.6f, value - 3, 0);
		_dots.Add(added);
		averageLine.localPosition = new Vector3(0, avg - 3, 0);
		info.text = $"Added {value}: the average of {_dots.Count} values is {avg:0.00}";
	}
}
