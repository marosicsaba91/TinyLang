using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Tiny.Editor
{
    /// <summary>
    /// Preferences > TinyLang (also Tools > TinyLang > Settings): the code box's font size (12-18).
    /// The font is always the bundled JetBrains Mono. Kept in EditorPrefs, so it is per user, for every project.
    /// </summary>
    static class TinyLangSettings
    {
        const string Path = "Preferences/TinyLang";

        [MenuItem("Tools/TinyLang/Settings")]
        static void Open() => SettingsService.OpenUserPreferences(Path);

        [SettingsProvider]
        static SettingsProvider Create() => new SettingsProvider(Path, SettingsScope.User)
        {
            label = "TinyLang",
            guiHandler = _ => Draw(),
            keywords = new[] { "TinyLang", "font", "code", "size" },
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

            EditorGUILayout.Space();
            Font font = CodeStyles.CurrentFont;
            EditorGUILayout.LabelField("Font in use", font != null ? font.name : "-", EditorStyles.miniLabel);
            EditorGUILayout.LabelField("Line height", CodeStyles.LineHeight.ToString("0.##") + " px", EditorStyles.miniLabel);
            if (CodeStyles.CurrentFontIsFallback)
                EditorGUILayout.HelpBox($"The bundled font for size {CodeStyles.FontSize} (Font/JetBrainsMono-{CodeStyles.FontSize}.ttf) is missing: the code box falls back to Consolas.", MessageType.Warning);

            EditorGUILayout.Space();
            if (GUILayout.Button("Reset to 14", GUILayout.Width(120)))
            {
                CodeStyles.FontSize = CodeStyles.DefaultFontSize;
                InternalEditorUtility.RepaintAllViews();
            }
        }
    }
}
