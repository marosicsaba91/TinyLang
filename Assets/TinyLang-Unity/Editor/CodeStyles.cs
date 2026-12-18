using Tiny.Compiler;
using UnityEditor;
using UnityEngine;
using Unity.Scripting.LifecycleManagement;

namespace Tiny.Editor
{
    /// <summary>The code box's views: the code with a value column beside it, the code only, or the variables table.</summary>
    enum CodeView { Split, Code, Variables }

    /// <summary>Fonts, colors and syntax highlighting of the TinyLang code box.</summary>
    [NoAutoStaticsCleanup]
    static class CodeStyles
    {
        static Font _font;
        static GUIStyle _code, _codeInput, _codeWrapped, _codeInputWrapped, _gutter, _cell, _summary;
        static bool _pro;

        public static bool Pro => EditorGUIUtility.isProSkin;

        static Color Hex(string hex) => ColorUtility.TryParseHtmlString(hex, out Color c) ? c : Color.magenta;

        /// <summary>The code's colors for the editor skin.</summary>
        public static CodePalette Palette => Pro ? CodePalette.Dark : CodePalette.Light;

        public static string KeywordHex => Palette.keyword;
        public static string TypeHex => Palette.type;
        public static string ValueTypeHex => Palette.valueType;
        public static string FunctionHex => Palette.function;
        public static string VariableHex => Palette.variable;
        public static string NumberHex => Palette.number;
        public static string StringHex => Palette.@string;
        public static string CommentHex => Palette.comment;
        public static string LinkHex => Palette.link;
        public static string SideHex => Palette.side;
        public static string PlainHex => Palette.plain;

        public static Color BoxBackground => Pro ? new(0.13f, 0.13f, 0.13f) : new Color(0.97f, 0.97f, 0.97f);
        /// <summary>The value column beside the code: the code box's colour, apart from it by a thin seam.</summary>
        public static Color ValueBackground => BoxBackground;
        public static Color Muted => Pro ? new(0.55f, 0.55f, 0.55f) : new Color(0.4f, 0.4f, 0.4f);
        public static Color ErrorColor => Pro ? new(1f, 0.35f, 0.35f) : new Color(0.8f, 0.1f, 0.1f);
        public static Color WarningColor => Pro ? new(1f, 0.75f, 0.25f) : new Color(0.7f, 0.45f, 0f);
        // The run's state colours: blue while it runs, yellow while it is paused (or has a pointer set
        // by hand). The pointer arrows, the wait / task bars, the Play / Pause button and the header's
        // state mark all use them.
        public static Color RunningTint => Pro ? new(0.45f, 0.66f, 0.95f) : new Color(0.2f, 0.45f, 0.85f);
        public static Color PausedTint => Pro ? new(0.95f, 0.85f, 0.3f) : new Color(0.65f, 0.5f, 0f);
        public static Color StateTint(bool paused) => paused ? PausedTint : RunningTint;

        /// <summary>How many characters wide a tab is drawn in the code box.</summary>
        public const int TabWidth = 2;

        static void Ensure()
        {
            // A missing font asset (e.g. mid-import) is retried every couple of seconds instead of sticking to the fallback.
            if (_code != null && _pro == Pro && _font != null &&
                (!_fontIsFallback || EditorApplication.timeSinceStartup < _retryAt)) return;
            _pro = Pro;
            if (_font == null || _fontIsFallback)
            {
                Font sized = SizedFont(FontSize);
                _fontIsFallback = sized == null;
                _retryAt = EditorApplication.timeSinceStartup + 2;
                _font = sized ?? Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Cascadia Mono", "Menlo", "DejaVu Sans Mono", "Courier New" }, FontSize);
                _pitchOf = null;
            }

            _code = new(EditorStyles.label)
            {
                font = _font,
                fontSize = FontSize,
                richText = true,
                wordWrap = false,
                clipping = TextClipping.Clip,
                alignment = TextAnchor.UpperLeft,
                padding = new(4, 4, 0, 0),
                margin = new(0, 0, 0, 0),
                border = new(0, 0, 0, 0),
            };
            _code.normal.textColor = Hex(PlainHex);

            // The real TextArea: the same metrics, but its text is invisible (the highlighted label behind shows it).
            _codeInput = new(_code) { richText = false };
            foreach (GUIStyleState s in new[] { _codeInput.normal, _codeInput.focused, _codeInput.hover, _codeInput.active,
                         _codeInput.onNormal, _codeInput.onFocused, _codeInput.onHover, _codeInput.onActive })
            {
                s.textColor = Color.clear;
                s.background = null;
            }

            _codeWrapped = new(_code) { wordWrap = true };
            _codeInputWrapped = new(_codeInput) { wordWrap = true };

            _gutter = new(_code) { alignment = TextAnchor.UpperRight, richText = false, padding = new(0, 6, 0, 0) };
            _gutter.normal.textColor = Muted;

            _cell = new(EditorStyles.label) { alignment = TextAnchor.MiddleRight, clipping = TextClipping.Clip, padding = new(4, 6, 0, 0) };
            _summary = new(EditorStyles.label) { alignment = TextAnchor.MiddleRight, clipping = TextClipping.Clip };
            _summary.normal.textColor = Muted;
        }

        public static GUIStyle Code { get { Ensure(); return _code; } }
        public static GUIStyle CodeInput { get { Ensure(); return _codeInput; } }
        /// <summary>The highlighted code's style, with or without word wrap.</summary>
        public static GUIStyle CodeText(bool wrap) { Ensure(); return wrap ? _codeWrapped : _code; }
        /// <summary>The code TextArea's style, with or without word wrap.</summary>
        public static GUIStyle CodeEdit(bool wrap) { Ensure(); return wrap ? _codeInputWrapped : _codeInput; }
        public static GUIStyle Gutter { get { Ensure(); return _gutter; } }
        public static GUIStyle Cell { get { Ensure(); return _cell; } }
        public static GUIStyle Summary { get { Ensure(); return _summary; } }

        // ---- The errors / warnings box: Unity's default editor font, not the code font --------------

        static GUIStyle _message, _messageInput;
        static float _messagePitch;

        static void EnsureMessage()
        {
            if (_message != null) return;
            _message = new(EditorStyles.label)
            {
                richText = true,
                wordWrap = false,
                clipping = TextClipping.Clip,
                alignment = TextAnchor.UpperLeft,
                padding = new(4, 4, 0, 0),
                margin = new(0, 0, 0, 0),
                border = new(0, 0, 0, 0),
            };
            _messageInput = new(_message) { richText = false };
            foreach (GUIStyleState s in new[] { _messageInput.normal, _messageInput.focused, _messageInput.hover, _messageInput.active,
                         _messageInput.onNormal, _messageInput.onFocused, _messageInput.onHover, _messageInput.onActive })
            {
                s.textColor = Color.clear;
                s.background = null;
            }
            float p = MeasurePitch(_message);
            _messagePitch = p > 0 ? p : _message.lineHeight;
        }

        public static GUIStyle Message { get { EnsureMessage(); return _message; } }
        public static GUIStyle MessageInput { get { EnsureMessage(); return _messageInput; } }
        /// <summary>Height of one line in the errors / warnings box.</summary>
        public static float MessageLineHeight { get { EnsureMessage(); return _messagePitch; } }

        // ---- Font settings (Preferences > TinyLang), kept in EditorPrefs ---------------------------

        const string FontSizePref = "TinyLang.CodeFontSize";
        public const int DefaultFontSize = 14;
        public const int MinFontSize = 12, MaxFontSize = 18;

        static bool _fontIsFallback;
        static double _retryAt;

        /// <summary>
        /// The bundled JetBrains Mono (Assets/TinyLang-Unity/Font/JetBrainsMono[wght].ttf), found by its GUID so moving
        /// the folder keeps it. Next to it is one copy per size (JetBrainsMono-12.ttf ... -18.ttf) whose line
        /// metrics are edited so the line height is a whole pixel: 12-15 -> 17 px, 16 -> 18, 17 -> 19, 18 -> 20 px.
        /// </summary>
        const string BundledFontGuid = "31fed17c66e0ff44790a5dcb842769a8";

        /// <summary>The copy of the bundled font made for this size, or null if it can't be found.</summary>
        public static Font SizedFont(int size)
        {
            string main = AssetDatabase.GUIDToAssetPath(BundledFontGuid);
            if (string.IsNullOrEmpty(main)) return null;
            string folder = System.IO.Path.GetDirectoryName(main).Replace('\\', '/');
            return AssetDatabase.LoadAssetAtPath<Font>($"{folder}/JetBrainsMono-{size}.ttf");
        }

        /// <summary>The font the code box draws with now (for the settings page).</summary>
        public static Font CurrentFont { get { Ensure(); return _font; } }
        public static bool CurrentFontIsFallback { get { Ensure(); return _fontIsFallback; } }

        public static int FontSize
        {
            get => Mathf.Clamp(EditorPrefs.GetInt(FontSizePref, DefaultFontSize), MinFontSize, MaxFontSize);
            set
            {
                EditorPrefs.SetInt(FontSizePref, Mathf.Clamp(value, MinFontSize, MaxFontSize));
                Reload();
            }
        }

        const string WordWrapPref = "TinyLang.WordWrap";

        /// <summary>Long lines wrap in the code box (display only: the code keeps its lines).</summary>
        public static bool WordWrap
        {
            get => EditorPrefs.GetBool(WordWrapPref, false);
            set => EditorPrefs.SetBool(WordWrapPref, value);
        }

        const string ViewPref = "TinyLang.View";

        /// <summary>What the code box shows, for every field: code and values, code only, or the variables table.</summary>
        public static CodeView View
        {
            get => (CodeView)Mathf.Clamp(EditorPrefs.GetInt(ViewPref, 0), 0, 2);
            set => EditorPrefs.SetInt(ViewPref, (int)value);
        }

        const string IndentGuidesPref = "TinyLang.IndentGuides";

        /// <summary>A thin colored line down each block's indentation, one color per depth.</summary>
        public static bool IndentGuides
        {
            get => EditorPrefs.GetBool(IndentGuidesPref, true);
            set => EditorPrefs.SetBool(IndentGuidesPref, value);
        }

        /// <summary>The indent guide of a block <paramref name="depth"/> tabs deep (1 = the first level): the palette's colors in turn, faded.</summary>
        public static Color IndentGuideColor(int depth)
        {
            CodePalette p = Palette;
            string[] hues = { p.keyword, p.function, p.type, p.number, p.@string };
            Color c = Hex(hues[(depth - 1) % hues.Length]);
            c.a = Pro ? 0.45f : 0.55f;
            return c;
        }

        const string FollowPointerPref = "TinyLang.FollowPointer";

        /// <summary>
        /// The code box scrolls to the main pointer when it moves to a line out of view: during a debug run of
        /// a method, and any run of a coroutine. Scrolling away by hand stays until the pointer moves again.
        /// </summary>
        public static bool FollowPointer
        {
            get => EditorPrefs.GetBool(FollowPointerPref, true);
            set => EditorPrefs.SetBool(FollowPointerPref, value);
        }

        const string KeepPlayModeEditsPref = "TinyLang.KeepPlayModeEdits";

        /// <summary>The code and link objects of fields on scene MonoBehaviours, changed in play mode, are kept when it ends.</summary>
        public static bool KeepPlayModeEdits
        {
            get => EditorPrefs.GetBool(KeepPlayModeEditsPref, true);
            set => EditorPrefs.SetBool(KeepPlayModeEditsPref, value);
        }

        /// <summary>Rebuilds the font and the styles (and re-measures the line height) on next use.</summary>
        public static void Reload()
        {
            _font = null;
            _code = null;
            _pitchOf = null;
            _pitch = 0;
        }

        static float _pitch;
        static GUIStyle _pitchOf;

        /// <summary>The laid-out line pitch, rounded when it is a whole number of pixels.</summary>
        static void MeasureLineHeight(GUIStyle code)
        {
            float p = MeasurePitch(code);
            if (p <= 0) p = code.lineHeight;
            _pitch = Mathf.Abs(p - Mathf.Round(p)) < 0.001f ? Mathf.Round(p) : p;
        }

        /// <summary>
        /// The distance between two line starts, from the caret positions of a 401-line text. Measured over many
        /// lines and rounded only when that close to whole: a pitch off by 0.02 px moved the code ~4 px away from
        /// its rows over a 165-line script.
        /// </summary>
        static float MeasurePitch(GUIStyle style)
        {
            const int n = 400;
            string text = string.Join("\n", System.Linq.Enumerable.Repeat("0", n + 1));
            var content = new GUIContent(text);
            var rect = new Rect(0, 0, 10000, 10000);
            float y0 = style.GetCursorPixelPosition(rect, content, 0).y;
            float yn = style.GetCursorPixelPosition(rect, content, n * 2).y;
            return (yn - y0) / n;
        }

        /// <summary>Height of one code line: the TextArea's line pitch measured from the text layout.</summary>
        public static float LineHeight
        {
            get
            {
                GUIStyle code = Code;
                if (_pitchOf != code || _pitch <= 0)
                {
                    MeasureLineHeight(code);
                    _pitchOf = code;
                }
                return _pitch;
            }
        }

        public static string Colored(string text, string hex) => CodeHighlight.Colored(text, hex);
        public static string Escape(string text) => CodeHighlight.Escape(text);
        public static string Highlight(string code, LanguageSchema schema) => CodeHighlight.Highlight(code, schema, Palette);
        public static string TypeHexOf(TinyType t) => Palette.TypeOf(t);
        public static string ColoredType(TinyType t) => CodeHighlight.ColoredType(t, Palette);
    }
}
