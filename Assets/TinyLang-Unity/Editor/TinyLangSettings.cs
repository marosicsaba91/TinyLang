using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Tiny.Editor
{
    /// <summary>
    /// Preferences > TinyLang: the code box's font size (12-18; Ctrl + mouse wheel over a code box changes
    /// it too), word wrap, the view and keeping play mode edits (those three also buttons on each field). The font is always the bundled JetBrains Mono. Kept in EditorPrefs, so it is per user, for every project.
    /// </summary>
    static class TinyLangSettings
    {
        public const string Path = "Preferences/TinyLang";

        [SettingsProvider]
        static SettingsProvider Create() => new(Path, SettingsScope.User)
        {
            label = "TinyLang",
            guiHandler = _ => Draw(),
            keywords = new[] { "TinyLang", "font", "code", "size", "wrap", "view", "variables", "play mode", "save" },
        };

        static void Draw()
        {
            EditorGUIUtility.labelWidth = 120;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Code box", EditorStyles.boldLabel);

            EditorGUI.BeginChangeCheck();
            int size = EditorGUILayout.IntSlider("Font size", CodeStyles.FontSize, CodeStyles.MinFontSize, CodeStyles.MaxFontSize);
            if (EditorGUI.EndChangeCheck())
            {
                CodeStyles.FontSize = size;
                InternalEditorUtility.RepaintAllViews();
            }
            if (CodeStyles.CurrentFontIsFallback)
                EditorGUILayout.HelpBox($"The bundled font for size {CodeStyles.FontSize} (Font/JetBrainsMono-{CodeStyles.FontSize}.ttf) is missing: the code box falls back to Consolas.", MessageType.Warning);

            EditorGUI.BeginChangeCheck();
            bool wrap = EditorGUILayout.Toggle(new GUIContent("Word wrap", "Long lines wrap in the code box; line numbers, breakpoints and values stay on their lines"), CodeStyles.WordWrap);
            if (EditorGUI.EndChangeCheck())
            {
                CodeStyles.WordWrap = wrap;
                InternalEditorUtility.RepaintAllViews();
            }

            EditorGUI.BeginChangeCheck();
            // In the action bar's order and names.
            CodeView view = (CodeView)EditorGUILayout.IntPopup(
                new GUIContent("View", "Code: the code only; Vars: a table of the variables and their values; Both: the code and its values"),
                (int)CodeStyles.View,
                new[] { new GUIContent("Code"), new GUIContent("Vars"), new GUIContent("Both") },
                new[] { (int)CodeView.Code, (int)CodeView.Variables, (int)CodeView.Split });
            if (EditorGUI.EndChangeCheck())
            {
                CodeStyles.View = view;
                InternalEditorUtility.RepaintAllViews();
            }

            EditorGUI.BeginChangeCheck();
            bool follow = EditorGUILayout.Toggle(new GUIContent("Follow pointer",
                "During a debug run of a method and any run of a coroutine, the code box scrolls to the pointer when it moves out of view"),
                CodeStyles.FollowPointer);
            if (EditorGUI.EndChangeCheck())
            {
                CodeStyles.FollowPointer = follow;
                InternalEditorUtility.RepaintAllViews();
            }

            EditorGUI.BeginChangeCheck();
            bool keep = EditorGUILayout.Toggle(new GUIContent("Keep play mode edits",
                "The code and [Ref] objects of TinyLang fields on scene MonoBehaviours, changed in play mode, are written back when play mode ends (the scene is marked changed, not saved)"),
                CodeStyles.KeepPlayModeEdits);
            if (EditorGUI.EndChangeCheck())
            {
                CodeStyles.KeepPlayModeEdits = keep;
                InternalEditorUtility.RepaintAllViews();
            }

            EditorGUILayout.Space();
            if (GUILayout.Button("Reset", GUILayout.Width(80))) ResetAll();
        }

        /// <summary>Every TinyLang preference back to its default.</summary>
        static void ResetAll()
        {
            CodeStyles.FontSize = CodeStyles.DefaultFontSize;
            CodeStyles.WordWrap = false;
            CodeStyles.View = CodeView.Split;
            CodeStyles.KeepPlayModeEdits = true;
            CodeStyles.FollowPointer = true;
            InternalEditorUtility.RepaintAllViews();
        }
    }
}
