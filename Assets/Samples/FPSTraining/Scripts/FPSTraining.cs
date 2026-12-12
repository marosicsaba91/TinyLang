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
	public TinyUnityCoroutine<TrainingLang, None, None> training;

	float _stepDoneUntil;

	void Awake()
	{
		training.ProgressChanged += OnProgressChanged;
		restartButton.onClick.AddListener(Restart);
	}

	void Start()
	{
		Restart();
	}

	void Update()
	{
		progressFill.anchorMax = new(training.Progress, 1);
		stepDoneBanner.SetActive(Time.time < _stepDoneUntil);
	}

	void Restart()
	{
		completePanel.SetActive(false);
		SetPlayerControl(true);
		training.Run(default, this, OnTrainingComplete);
	}

	void OnProgressChanged(float progress)
	{
		if (progress < 1) _stepDoneUntil = Time.time + stepDoneSeconds;
	}

	void OnTrainingComplete(None _)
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
