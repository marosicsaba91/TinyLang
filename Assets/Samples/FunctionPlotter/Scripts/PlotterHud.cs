using System;
using UnityEngine;

namespace Tiny.Samples.FunctionPlotter
{
    /// <summary>
    /// On-screen panel: for each plotter, how often its method ran this frame and how long that took,
    /// and buttons that switch it to another preset script.
    /// </summary>
    public class PlotterHud : MonoBehaviour
    {
        public CurvePlotter[] plotters = new CurvePlotter[0];

        static readonly CurvePreset[] Presets = (CurvePreset[])Enum.GetValues(typeof(CurvePreset));

        void OnGUI()
        {
            GUILayout.BeginArea(new Rect(10, 10, 430, Screen.height - 20));
            foreach (CurvePlotter plotter in plotters)
            {
                if (plotter == null) continue;
                GUILayout.BeginVertical(GUI.skin.box);
                string stats = plotter.Problem ?? $"{plotter.CallsLastFrame} calls, {plotter.MsLastFrame:0.00} ms per frame";
                GUILayout.Label($"{plotter.name}: {stats}");
                GUILayout.BeginHorizontal();
                foreach (CurvePreset preset in Presets)
                {
                    bool current = plotter.Preset == preset;
                    if (GUILayout.Toggle(current, preset.ToString(), GUI.skin.button) && !current)
                        plotter.SetPreset(preset);
                }
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
            }
            GUILayout.Label("Select a plotter and edit its code in the Inspector.");
            GUILayout.EndArea();
        }
    }
}
