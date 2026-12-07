using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using None = System.ValueTuple;

namespace Tiny.Samples;

/// <summary>Runs the training on Play, shows its prog on the progress bar, and the complete panel when it ends.</summary>
public class UITraining : MonoBehaviour
{
	public TinyUnityCoroutine<TrainingLang, None, None> training;
	public RectTransform progressFill;
	public GameObject completePanel;
	public Button restartButton;

	void Start()
	{
		restartButton.onClick.AddListener(Restart);
		Restart();
	}

	void Update() => progressFill.anchorMax = new Vector2(training.Coroutine.Progress, 1);

	void Restart()
	{
		completePanel.SetActive(false);
		StartCoroutine(Train());
	}

	IEnumerator Train()
	{
		TinyCoroutine<TrainingLang, None, None> run = training.Run(default, this);
		yield return run;
		if (run.IsDone) OnTrainingComplete();
	}

	void OnTrainingComplete() => completePanel.SetActive(true);
}
