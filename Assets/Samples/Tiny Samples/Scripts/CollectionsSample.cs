using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>list, set and map: literals, x[i], methods and for (x in …). Rates a new list of scores every few seconds.</summary>
public class CollectionsSample : MonoBehaviour
{
	public TinyUnityMethod<UniLang, List<int>, (int best, List<int> passed, Dictionary<string, int> grades)> rate;
	[SerializeField] Transform[] bars;
	[SerializeField] Text[] labels;
	[SerializeField] Text info;

	float _next;

	void Update()
	{
		if (Time.time < _next) return;
		_next = Time.time + 2.5f;
		List<int> scores = new();
		for (int i = 0; i < bars.Length; i++) scores.Add(Random.Range(20, 101));
		(int best, List<int> passed, Dictionary<string, int> grades) = rate.Run(scores, this);
		for (int i = 0; i < bars.Length; i++)
		{
			int score = scores[i];
			bars[i].localScale = new Vector3(1, score / 20f, 1);
			bars[i].GetComponentInChildren<Renderer>().material.color =
				score == best ? new Color(1f, 0.8f, 0.3f) : passed.Contains(score) ? new Color(0.3f, 0.85f, 0.4f) : new Color(0.95f, 0.35f, 0.3f);
			labels[i].text = score.ToString();
		}
		info.text = $"best {best}, passed {passed.Count} of {scores.Count}\ngrades: {string.Join("   ", grades.Select(g => g.Key + " × " + g.Value))}";
	}
}
