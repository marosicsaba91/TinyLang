using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>The math library (Clamp01, Remap, Lerp, Round): an explosion's damage falls off with the distance of each target.</summary>
public class MathSample : MonoBehaviour
{
	public TinyUnityMethod<UniLang, float, float> falloff;
	public Transform bomb;
	public Transform[] targets;
	public Text[] labels;
	public float blastSpeed = 12;

	float _blastTime = -10;

	void Update()
	{
		float since = Time.time - _blastTime;
		if (since > 2.5f)
		{
			_blastTime = Time.time;
			since = 0;
		}
		bomb.localScale = Vector3.one * (0.6f + 1.5f * Mathf.Max(0, 1 - since * 3));
		for (int i = 0; i < targets.Length; i++)
		{
			float distance = targets[i].position.x - bomb.position.x;
			bool reached = since * blastSpeed >= distance;
			float damage = reached ? falloff.Run(distance, this) : 0;
			targets[i].localScale = new Vector3(1, Mathf.Max(0.05f, damage / 25), 1);
			labels[i].text = reached ? damage.ToString() : "";
		}
	}
}
