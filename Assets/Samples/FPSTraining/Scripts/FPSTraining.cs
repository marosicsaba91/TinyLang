using System.Collections;
using Tiny.Runtime;
using UnityEngine;
using UnityEngine.UI;
using None = System.ValueTuple;

namespace Tiny.Samples;

/// <summary>
/// Runs the training on Play with the player in control, shows its prog on the progress bar, flashes the step done
/// banner each time prog grows, and shows the complete panel when it ends.
/// </summary>
public class FPSTraining : MonoBehaviour
{
	public TinyUnityCoroutine<TrainingLang, None, None> training;
	public FirstPersonPlayer player;
	public RectTransform progressFill;
	public GameObject stepDoneBanner;
	public float stepDoneSeconds = 1.5f;
	public GameObject completePanel;
	public Button restartButton;

	float stepDoneUntil;

	void Start()
	{
		restartButton.onClick.AddListener(Restart);
		Restart();
	}

	void Update()
	{
		progressFill.anchorMax = new Vector2(training.Coroutine.Progress, 1);
		stepDoneBanner.SetActive(Time.time < stepDoneUntil);
	}

	void Restart()
	{
		completePanel.SetActive(false);
		SetPlayerControl(true);
		StartCoroutine(Train());
	}

	IEnumerator Train()
	{
		TinyCoroutine<TrainingLang, None, None> run = training.Run(default, this);
		run.ProgressChanged += OnProgressChanged;
		yield return run;
		run.ProgressChanged -= OnProgressChanged;
		if (run.IsDone) OnTrainingComplete();
	}

	void OnProgressChanged(float progress)
	{
		if (progress < 1) stepDoneUntil = Time.time + stepDoneSeconds;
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
