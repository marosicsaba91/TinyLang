using System.Collections.Generic;
using UnityEngine;

namespace Tiny.Samples;

/// <summary>List, Set and Map: literals, x[i], methods and for (x in …).</summary>
public class CollectionsSample : MonoBehaviour
{
	public TinyUnityMethod<UniLang, List<int>, (int best, List<int> passed, Dictionary<string, int> grades)> rate;

	void Start()
	{
		(int best, List<int> passed, Dictionary<string, int> grades) = rate.Run([52, 91, 77, 38, 66, 91], this);
		Debug.Log($"Best {best}, passed: {string.Join(", ", passed)}, grades: {string.Join(", ", grades)}", this);
	}
}