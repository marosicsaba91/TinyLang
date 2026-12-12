using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>for and while loops, ++ / --: a column per number, as tall as its Collatz steps to 1.</summary>
public class LoopsSample : MonoBehaviour
{
	public TinyUnityMethod<UniLang, int, (int evens, int odds, int steps)> count;
	public Transform column;
	public Text info;
	public int last = 60;

	readonly List<Transform> _columns = new();
	float _next;

	void Update()
	{
		if (Time.time < _next) return;
		if (_columns.Count == last)
		{
			foreach (Transform c in _columns) Destroy(c.gameObject);
			_columns.Clear();
		}
		int n = _columns.Count + 1;
		(int evens, int odds, int steps) = count.Run(n, this);
		Transform added = Instantiate(column, column.parent);
		added.gameObject.SetActive(true);
		added.localPosition = column.localPosition + new Vector3(n * 0.2f, 0, 0);
		added.localScale = new Vector3(1, Mathf.Max(0.05f, steps * 0.05f), 1);
		_columns.Add(added);
		info.text = $"1..{n}: {evens} even and {odds} odd numbers\n{n} reaches 1 in {steps} Collatz steps";
		_next = Time.time + (n == last ? 2 : 0.15f);
	}
}
