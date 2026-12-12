using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>if / else if / else, the ?: operator and the logic operators grade a few random scores.</summary>
public class ConditionsSample : MonoBehaviour
{
	public TinyUnityMethod<UniLang, (int score, bool bonus), string> grade;
	public Transform[] bars;
	public Text[] labels;

	float _next;

	void Update()
	{
		if (Time.time < _next) return;
		_next = Time.time + 2;
		for (int i = 0; i < bars.Length; i++)
		{
			int score = Random.Range(20, 101);
			bool bonus = Random.value < 0.3f;
			string letter = grade.Run((score, bonus), this);
			bars[i].localScale = new Vector3(1, score / 20f, 1);
			bars[i].GetComponentInChildren<Renderer>().material.color = LetterColor(letter);
			labels[i].text = $"<b>{letter}</b>\n{score}{(bonus ? " + bonus" : "")}";
		}
	}

	static Color LetterColor(string letter) => letter switch
	{
		"A" => new Color(0.3f, 0.85f, 0.4f),
		"B" => new Color(0.3f, 0.7f, 0.95f),
		"C" => new Color(1f, 0.8f, 0.3f),
		_ => new Color(0.95f, 0.35f, 0.3f),
	};
}
