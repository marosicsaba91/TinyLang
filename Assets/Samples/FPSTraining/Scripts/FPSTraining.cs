using System.Collections;
using Tiny.Runtime;
using UnityEngine;
using UnityEngine.UI;
using None = System.ValueTuple;

namespace Tiny.Samples;

public class FPSTraining : MonoBehaviour
{
	public FirstPersonPlayer player;
	public RectTransform progressFill;
	public GameObject stepDoneBanner;
	public float stepDoneSeconds = 1.5f;
	public GameObject completePanel;
	public Button restartButton;
	[Space]
	public UniCoroutine<TrainingLang, None, None> training;

	float _stepDoneUntil;

	void Start()
	{
		restartButton.onClick.AddListener(Restart);
		Restart();
	}

	void Update()
	{
		progressFill.anchorMax = new Vector2(training.LastRun?.Progress ?? 0, 1);
		stepDoneBanner.SetActive(Time.time < _stepDoneUntil);
	}

	void Restart()
	{
		completePanel.SetActive(false);
		SetPlayerControl(true);
		StartCoroutine(Train());
	}

	IEnumerator Train()
	{
		TinyRun<None> run = training.Run(default, this);
		Execution execution = training.LastRun;
		execution.ProgressChanged += OnProgressChanged;
		yield return run;
		execution.ProgressChanged -= OnProgressChanged;
		if (run.IsDone) OnTrainingComplete();
	}

	void OnProgressChanged(float progress)
	{
		if (progress < 1) _stepDoneUntil = Time.time + stepDoneSeconds;
	}

	void OnTrainingComplete()
	{
		SetPlayerControl(false);
		completePanel.SetActive(true);
	}

	void SetPlayerControl(bool on)
	{
		player.enabled = on;
		Cursor.lockState = on ? CursorLockMode.Locked : CursorLockMode.None;
		Cursor.visible = !on;
	}
}
