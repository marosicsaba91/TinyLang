using UnityEngine;

namespace Tiny.Samples
{
	/// <summary>if / else if / else, the ?: operator and the logic operators.</summary>
	public class ConditionsSample : MonoBehaviour
	{
		public UniMethod<UniLang, (int score, bool bonus), string> grade;

		void Start()
		{
			foreach (int score in new[] { 95, 80, 72, 30 })
				Debug.Log($"Score {score}: {grade.Run((score, false), this)}, with bonus: {grade.Run((score, true), this)}", this);
		}
	}
}
