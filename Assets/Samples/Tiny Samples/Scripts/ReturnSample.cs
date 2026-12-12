using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>return ends the run early: the grid checks 0..99 one by one and lights up the primes.</summary>
public class ReturnSample : MonoBehaviour
{
	[SerializeField] TinyUnityMethod<UniLang, int, bool> isPrime;
	[SerializeField] Transform cell;
	[SerializeField] Text info;
	[SerializeField] Color primeColor = new(1f, 0.8f, 0.3f);
	[SerializeField] Color otherColor = new(0.3f, 0.32f, 0.38f);

	readonly List<Transform> _cells = new();
	int _checked;
	int _primes;
	float _next;

	void Start()
	{
		for (int i = 0; i < 100; i++)
		{
			Transform added = Instantiate(cell, cell.parent);
			added.gameObject.SetActive(true);
			added.localPosition = cell.localPosition + new Vector3(i % 10, -(i / 10), 0) * 0.6f;
			_cells.Add(added);
		}
		Clear();
	}

	void Update()
	{
		if (Time.time < _next) return;
		if (_checked == _cells.Count) Clear();
		bool prime = isPrime.Run(_checked, this);
		Transform c = _cells[_checked];
		c.localScale = Vector3.one * (prime ? 0.5f : 0.3f);
		c.GetComponent<Renderer>().material.color = prime ? primeColor : otherColor;
		if (prime) _primes++;
		info.text = $"{_checked} is {(prime ? "" : "not ")}a prime\n{_primes} primes so far";
		_checked++;
		_next = Time.time + (_checked == _cells.Count ? 2 : 0.08f);
	}

	void Clear()
	{
		foreach (Transform c in _cells)
		{
			c.localScale = Vector3.one * 0.15f;
			c.GetComponent<Renderer>().material.color = otherColor;
		}
		_checked = 0;
		_primes = 0;
	}
}
