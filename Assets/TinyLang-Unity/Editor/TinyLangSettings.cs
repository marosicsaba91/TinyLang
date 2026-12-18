using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Tiny.Editor
{
    /// <summary>
    /// Preferences > TinyLang: the code box's font size (12-18; Ctrl + mouse wheel over a code box changes
    /// it too), word wrap, the view and keeping play mode edits (those three also buttons on each field), and the code box's shortcuts. The font is always the bundled JetBrains Mono. Kept in EditorPrefs, so it is per user, for every project.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    static class TinyLangSettings
    {
        public const string Path = "Preferences/TinyLang";

        [SettingsProvider]
        static SettingsProvider Create() => new(Path, SettingsScope.User)
        {
            label = "TinyLang",
            guiHandler = _ => Draw(),
            keywords = new[] { "TinyLang", "font", "code", "size", "wrap", "view", "variables", "play mode", "save", "shortcuts", "keys" },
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
            bool guides = EditorGUILayout.Toggle(new GUIContent("Indent guides",
                "A thin colored line down each block's indentation, one color per depth"), CodeStyles.IndentGuides);
            if (EditorGUI.EndChangeCheck())
            {
                CodeStyles.IndentGuides = guides;
                InternalEditorUtility.RepaintAllViews();
            }

            EditorGUI.BeginChangeCheck();
            // In the action bar's order and names.
            CodeView view = (CodeView)EditorGUILayout.IntPopup(
                new GUIContent("View", "Code: the code only; State: a table of the variables and their values; Both: the code and its values"),
                (int)CodeStyles.View,
                new[] { new GUIContent("Code"), new GUIContent("State"), new GUIContent("Both") },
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
                "The code and link objects of TinyLang fields on scene MonoBehaviours, changed in play mode, are written back when play mode ends (the scene is marked changed, not saved)"),
                CodeStyles.KeepPlayModeEdits);
            if (EditorGUI.EndChangeCheck())
            {
                CodeStyles.KeepPlayModeEdits = keep;
                InternalEditorUtility.RepaintAllViews();
            }

            EditorGUILayout.Space();
            DrawShortcuts();

            EditorGUILayout.Space();
            if (GUILayout.Button("Reset", GUILayout.Width(80))) ResetAll();
        }

        // The shortcut being set: its first key, once pressed, waits for a second (a chord) or Enter.
        static TinyCommand? _capturing;
        static KeyStroke? _captured;

        static void DrawShortcuts()
        {
            EditorGUILayout.LabelField(new GUIContent("Shortcuts",
                "In the code box. Click a shortcut and press its keys: one key, or two for a chord (then Enter to keep only the first). Esc cancels."),
                EditorStyles.boldLabel);
            foreach (TinyCommand c in TinyShortcuts.All)
            {
                Rect row = EditorGUILayout.GetControlRect();
                Rect field = EditorGUI.PrefixLabel(new Rect(row.x, row.y, row.width - 24, row.height), new GUIContent(TinyShortcuts.Label(c)));
                bool capturing = _capturing == c;
                int id = GUIUtility.GetControlID(FocusType.Keyboard, field);
                Event e = Event.current;
                if (capturing && GUIUtility.keyboardControl != id) _capturing = null;

                if (e.type == EventType.MouseDown && field.Contains(e.mousePosition))
                {
                    _capturing = c;
                    _captured = null;
                    GUIUtility.keyboardControl = id;
                    e.Use();
                }
                else if (capturing && e.type == EventType.KeyDown && e.keyCode != KeyCode.None && !IsModifier(e.keyCode))
                {
                    e.Use();
                    if (e.keyCode == KeyCode.Escape) _capturing = null;
                    else if (_captured is KeyStroke first && e.keyCode is KeyCode.Return or KeyCode.KeypadEnter && !e.control && !e.command)
                        Finish(c, new[] { first });
                    else if (_captured is KeyStroke first2) Finish(c, new[] { first2, KeyStroke.Of(e) });
                    else _captured = KeyStroke.Of(e);
                }
                else if (capturing && e.type == EventType.KeyDown) e.Use();

                string text = !capturing ? TinyShortcuts.Text(c)
                    : _captured is KeyStroke k ? k + ", … (second key, or Enter)"
                    : "Press the keys…";
                GUIStyle style = capturing ? EditorStyles.textField : EditorStyles.miniButton;
                if (e.type == EventType.Repaint) style.Draw(field, new GUIContent(text), id, capturing);

                using (new EditorGUI.DisabledScope(TinyShortcuts.IsDefault(c)))
                    if (GUI.Button(new Rect(row.xMax - 20, row.y, 20, row.height), new GUIContent("↺", "Back to the default")))
                        TinyShortcuts.Reset(c);

                if (TinyShortcuts.ConflictOf(c) is TinyCommand other)
                    EditorGUILayout.HelpBox($"{TinyShortcuts.Label(c)} and {TinyShortcuts.Label(other)} share keys: only one of them can run.", MessageType.Warning);
            }
        }

        static void Finish(TinyCommand c, KeyStroke[] strokes)
        {
            TinyShortcuts.Set(c, strokes);
            _capturing = null;
            _captured = null;
            GUIUtility.keyboardControl = 0;
        }

        static bool IsModifier(KeyCode k) => k is KeyCode.LeftControl or KeyCode.RightControl or KeyCode.LeftShift
            or KeyCode.RightShift or KeyCode.LeftAlt or KeyCode.RightAlt or KeyCode.LeftCommand or KeyCode.RightCommand;

        /// <summary>Every TinyLang preference back to its default.</summary>
        static void ResetAll()
        {
            CodeStyles.FontSize = CodeStyles.DefaultFontSize;
            CodeStyles.WordWrap = false;
            CodeStyles.IndentGuides = true;
            CodeStyles.View = CodeView.Split;
            CodeStyles.KeepPlayModeEdits = true;
            CodeStyles.FollowPointer = true;
            foreach (TinyCommand c in TinyShortcuts.All) TinyShortcuts.Reset(c);
            InternalEditorUtility.RepaintAllViews();
        }
    }
}
