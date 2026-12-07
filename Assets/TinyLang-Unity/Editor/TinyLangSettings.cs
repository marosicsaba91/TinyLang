using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Tiny.Editor
{
    /// <summary>
    /// Preferences > TinyLang: the code box's font size (12-18; Ctrl + mouse wheel over a code box changes
    /// it too) and word wrap (also a button on each field). The font is always the bundled JetBrains Mono. Kept in EditorPrefs, so it is per user, for every project.
    /// </summary>
    static class TinyLangSettings
    {
        const string Path = "Preferences/TinyLang";

        [SettingsProvider]
        static SettingsProvider Create() => new(Path, SettingsScope.User)
        {
            label = "TinyLang",
            guiHandler = _ => Draw(),
            keywords = new[] { "TinyLang", "font", "code", "size", "wrap" },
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

            EditorGUILayout.Space();
            if (GUILayout.Button("Reset", GUILayout.Width(80))) ResetAll();
        }

        /// <summary>Every TinyLang preference back to its default.</summary>
        static void ResetAll()
        {
            CodeStyles.FontSize = CodeStyles.DefaultFontSize;
            CodeStyles.WordWrap = false;
            InternalEditorUtility.RepaintAllViews();
        }
    }
}
