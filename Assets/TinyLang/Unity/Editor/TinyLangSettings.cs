using System;
using System.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using Unity.Scripting.LifecycleManagement;

namespace Tiny.Editor
{
    /// <summary>
    /// Preferences > TinyLang (also Tools > TinyLang > Settings): the code box's font and font size.
    /// Kept in EditorPrefs, so they are per user, for every project.
    /// </summary>
    [NoAutoStaticsCleanup]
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

        static string[] _fonts;

        static void Draw()
        {
            // The bundled font first, then the installed ones.
            _fonts ??= new[] { CodeStyles.BundledFontName }.Concat(Font.GetOSInstalledFontNames()).ToArray();
            EditorGUIUtility.labelWidth = 120;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Code box", EditorStyles.boldLabel);

            string font = CodeStyles.FontName;
            int index = Array.IndexOf(_fonts, font);
            EditorGUI.BeginChangeCheck();
            if (index >= 0)
                index = EditorGUILayout.Popup("Font", index, _fonts);
            else
                font = EditorGUILayout.TextField("Font", font);
            if (EditorGUI.EndChangeCheck())
            {
                CodeStyles.FontName = index >= 0 ? _fonts[index] : font;
                InternalEditorUtility.RepaintAllViews();
            }
            if (index < 0)
                EditorGUILayout.HelpBox($"'{font}' is not installed: the code box falls back to Consolas (or another monospace font).", MessageType.Warning);

            EditorGUI.BeginChangeCheck();
            int size = EditorGUILayout.IntSlider("Size", CodeStyles.FontSize, CodeStyles.MinFontSize, CodeStyles.MaxFontSize);
            if (EditorGUI.EndChangeCheck())
            {
                CodeStyles.FontSize = size;
                InternalEditorUtility.RepaintAllViews();
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Line height", CodeStyles.LineHeight.ToString("0.##") + " px", EditorStyles.miniLabel);

            EditorGUILayout.Space();
            if (CodeStyles.FontName == CodeStyles.BundledFontName && CodeStyles.BundledFont == null)
                EditorGUILayout.HelpBox("The bundled JetBrains Mono font asset is missing: the code box falls back to Consolas (or another monospace font).", MessageType.Warning);

            EditorGUILayout.Space();
            if (GUILayout.Button("Reset to JetBrains Mono 14", GUILayout.Width(190)))
            {
                CodeStyles.FontName = CodeStyles.DefaultFontName;
                CodeStyles.FontSize = CodeStyles.DefaultFontSize;
                InternalEditorUtility.RepaintAllViews();
            }
        }
    }
}
