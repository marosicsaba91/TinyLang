using UnityEngine;

namespace Tiny.Samples.FunctionPlotter;

public class PlotterHud : MonoBehaviour
{
	[SerializeField] CurvePlotter[] plotters = [];
        
	void OnGUI()
	{
		GUILayout.BeginArea(new(10, 10, 430, Screen.height - 20));
		foreach (CurvePlotter plotter in plotters)
		{
			if (plotter == null) continue;
			GUILayout.Label($"{plotter.name}: {plotter.SampleCount} samples, {plotter.LastMilliseconds:0.00} ms", GUI.skin.box);
		}
		GUILayout.EndArea();
	}
}