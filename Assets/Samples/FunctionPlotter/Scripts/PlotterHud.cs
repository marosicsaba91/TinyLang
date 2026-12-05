using UnityEngine;

namespace Tiny.Samples.FunctionPlotter
{
    /// <summary>
    /// On-screen panel: for each plotter, how many samples it computed in the last frame, how long
    /// that took, and whether it succeeded.
    /// </summary>
    public class PlotterHud : MonoBehaviour
    {
        public CurvePlotter[] plotters = new CurvePlotter[0];

        void OnGUI()
        {
            GUILayout.BeginArea(new Rect(10, 10, 430, Screen.height - 20));
            foreach (CurvePlotter plotter in plotters)
            {
                if (plotter == null) continue;
                string result = plotter.Problem == null ? "OK" : "failed: " + plotter.Problem;
                GUILayout.Label($"{plotter.name}: {plotter.CallsLastFrame} samples, {plotter.MsLastFrame:0.00} ms, {result}");
            }
            GUILayout.EndArea();
        }
    }
}
