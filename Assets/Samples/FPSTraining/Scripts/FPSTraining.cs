using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using None = System.ValueTuple;

namespace Tiny.Samples;

/// <summary>Runs the training on Play with the player in control, shows its prog on the progress bar, and the complete panel when it ends.</summary>
public class FPSTraining : MonoBehaviour
{
	public UniCoroutine<TrainingLang, None, None> training;
	public FirstPersonPlayer player;
	public RectTransform progressFill;
	public GameObject completePanel;
	public Button restartButton;

	void Start()
	{
		restartButton.onClick.AddListener(Restart);
		Restart();
	}

	void Update() => progressFill.anchorMax = new Vector2(training.LastRun?.Progress ?? 0, 1);

	void Restart()
	{
		completePanel.SetActive(false);
		SetPlayerControl(true);
		StartCoroutine(Train());
	}

	IEnumerator Train()
	{
		TinyRun<None> run = training.Run(default, this);
		yield return run;
		if (run.IsDone) OnTrainingComplete();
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
