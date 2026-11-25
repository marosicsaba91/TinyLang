using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Tiny.Editor
{
    /// <summary>
    /// Drives <see cref="TinyRunner"/> in Edit mode (Inspector runs of a TinyCoroutine, in real time),
    /// repaints the Inspector while runs are active (also in Play mode), and stops every run when
    /// Play mode starts or ends.
    /// </summary>
    [InitializeOnLoad]
    // Static caches and session state that may outlive a Play-mode change (runs are stopped on it).
    [NoAutoStaticsCleanup]
    static class EditorTicker
    {
        static double _last;
        static double _lastRepaint;
        static bool _hadRuns;

        static EditorTicker()
        {
            _last = EditorApplication.timeSinceStartup;
            EditorApplication.update += Update;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.ExitingPlayMode)
                    TinyRunner.StopAll();
            };
        }

        static void Update()
        {
            double now = EditorApplication.timeSinceStartup;
            float dt = (float)(now - _last);
            _last = now;
            if (TinyRunner.ActiveCount == 0 && !_hadRuns) return;
            if (!Application.isPlaying) TinyRunner.TickAll(dt);
            bool ended = TinyRunner.ActiveCount == 0;
            _hadRuns = !ended;
            if (ended || now - _lastRepaint > 0.05)
            {
                _lastRepaint = now;
                InternalEditorUtility.RepaintAllViews();
            }
        }
    }
}
