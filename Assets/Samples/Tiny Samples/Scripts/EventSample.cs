using SharedState;
using UnityEngine;
using UnityEngine.UI;

namespace Tiny.Samples;

/// <summary>TinyUnityEvents: scripts that run while listened to, start over when they end, and invoke C#. The score climbs by itself; flip a lever to ring the bell.</summary>
public class EventSample : MonoBehaviour
{
	public TinyUnityEvent<SampleLang, int> milestone;
	public TinyUnityEvent<SampleLang> leverMoved;
	public IntState score;
	public Text scoreLabel;
	public Text milestoneLabel;
	public Transform star;
	public Transform bell;

	float _milestoneTime = -10;
	float _leverTime = -10;
	float _nextPoint;

	void OnEnable()
	{
		milestone.Invoked += OnMilestone;
		leverMoved.Invoked += OnLeverMoved;
	}

	void OnDisable()
	{
		milestone.Invoked -= OnMilestone;
		leverMoved.Invoked -= OnLeverMoved;
	}

	void Update()
	{
		if (Time.time >= _nextPoint)
		{
			_nextPoint = Time.time + 0.3f;
			score.Value++;
			scoreLabel.text = "Score: " + score.Value;
		}
		star.localScale = Vector3.one * (1 + 1.5f * Pop(_milestoneTime));
		star.Rotate(0, 0, 90 * Time.deltaTime);
		bell.localScale = Vector3.one * (1 + Pop(_leverTime));
	}

	static float Pop(float since) => Mathf.Max(0, 1 - (Time.time - since) * 2);

	void OnMilestone(int reached)
	{
		_milestoneTime = Time.time;
		milestoneLabel.text = "Milestone " + reached + "!";
	}

	void OnLeverMoved() => _leverTime = Time.time;
}
