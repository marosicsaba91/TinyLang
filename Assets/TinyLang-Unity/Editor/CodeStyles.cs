using System.Collections.Generic;
using System.Text;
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

        // Palette (dark skin / light skin), close to the mockups.
        public static string KeywordHex => Pro ? "#C586C0" : "#AF00DB";
        /// <summary>Reference types: objects, list / set / map, task.</summary>
        public static string TypeHex => Pro ? "#4EC9B0" : "#267F99";
        /// <summary>Value (data) types: bool, int, float, string, registered values (Vector2...), enums, pair.</summary>
        public static string ValueTypeHex => Pro ? "#86C691" : "#2E7D32";
        public static string FunctionHex => Pro ? "#DCDCAA" : "#795E26";
        public static string VariableHex => Pro ? "#9CDCFE" : "#001080";
        public static string NumberHex => Pro ? "#B5CEA8" : "#098658";
        public static string StringHex => Pro ? "#CE9178" : "#A31515";
        public static string CommentHex => Pro ? "#6A9955" : "#008000";
        public static string LinkHex => Pro ? "#C586C0" : "#AF00DB";
        public static string SideHex => Pro ? "#569CD6" : "#0000FF";
        public static string PlainHex => Pro ? "#D4D4D4" : "#1E1E1E";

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
        /// The bundled JetBrains Mono (Assets/TinyLang/Unity/Font/JetBrainsMono[wght].ttf), found by its GUID so moving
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

        public static string Colored(string text, string hex) => "<color=" + hex + ">" + Escape(text) + "</color>";

        /// <summary>Keeps code text from being read as a rich-text tag.</summary>
        public static string Escape(string text)
        {
            if (text.IndexOf('<') < 0) return text;
            var sb = new StringBuilder(text.Length + 8);
            for (int i = 0; i < text.Length; i++)
            {
                sb.Append(text[i]);
                if (text[i] == '<' && i + 1 < text.Length && "bisc/mqBISCMQ".IndexOf(text[i + 1]) >= 0) sb.Append('​');
            }
            return sb.ToString();
        }

        /// <summary>Rich text for the code, colored by token. The characters are exactly the code's, so it lines up with the TextArea.</summary>
        public static string Highlight(string code, LanguageSchema schema)
        {
            if (string.IsNullOrEmpty(code)) return "";
            List<Token> tokens = Lexer.Tokenize(code, new());
            var sb = new StringBuilder(code.Length * 2);
            int pos = 0;
            for (int t = 0; t < tokens.Count; t++)
            {
                Token tok = tokens[t];
                if (tok.kind == TokenKind.EndOfFile || tok.kind == TokenKind.NewLine ||
                    tok.kind == TokenKind.Indent || tok.kind == TokenKind.Dedent) continue;
                if (tok.span.Start > pos) AppendGap(sb, code, pos, tok.span.Start);
                string text = code.Substring(tok.span.Start, tok.span.Length);
                sb.Append(Colored(text, ColorOf(tok, t > 0 ? tokens[t - 1] : null, t + 1 < tokens.Count ? tokens[t + 1] : null, schema)));
                pos = tok.span.End;
            }
            if (pos < code.Length) AppendGap(sb, code, pos, code.Length);
            return sb.ToString();
        }

        /// <summary>Whitespace, comments and characters the lexer skipped.</summary>
        public static string TypeHexOf(TinyType t) =>
            t.kind is TypeKind.Reference or TypeKind.List or TypeKind.Set or TypeKind.Map or TypeKind.Task ? TypeHex : ValueTypeHex;

        /// <summary>A type's name in the code's colors: map&lt;string, list&lt;int&gt;&gt; colors each part.</summary>
        public static string ColoredType(TinyType t)
        {
            if (!t.IsCollection && t.kind != TypeKind.Pair) return Colored(t.name, TypeHexOf(t));
            var sb = new StringBuilder(Colored(t.name.Substring(0, t.name.IndexOf('<')), TypeHexOf(t))).Append(Colored("<", PlainHex));
            if (t.KeyType != null) sb.Append(ColoredType(t.KeyType)).Append(Colored(", ", PlainHex));
            return sb.Append(ColoredType(t.ElementType)).Append(Colored(">", PlainHex)).ToString();
        }

        static void AppendGap(StringBuilder sb, string code, int from, int to)
        {
            int i = from;
            while (i < to)
            {
                int comment = i;
                while (comment + 1 < to && !(code[comment] == '/' && (code[comment + 1] == '/' || code[comment + 1] == '*'))) comment++;
                if (comment + 1 >= to)
                {
                    sb.Append(Colored(code.Substring(i, to - i), PlainHex));
                    return;
                }
                if (comment > i) sb.Append(Colored(code.Substring(i, comment - i), PlainHex));
                int end = code[comment + 1] == '/' ? code.IndexOf('\n', comment) : Lexer.BlockCommentEnd(code, comment);
                if (end < 0 || end > to) end = to;
                sb.Append(Colored(code.Substring(comment, end - comment), CommentHex));
                i = end;
            }
        }

        static string ColorOf(Token tok, Token previous, Token next, LanguageSchema schema)
        {
            switch (tok.kind)
            {
                case TokenKind.If:
                case TokenKind.Else:
                case TokenKind.While:
                case TokenKind.For:
                case TokenKind.Fork:
                case TokenKind.Loop:
                case TokenKind.Stop:
                case TokenKind.Break:
                case TokenKind.Continue:
                case TokenKind.Return:
                case TokenKind.Invoke:
                case TokenKind.Wait:
                    return KeywordHex;
                case TokenKind.True:
                case TokenKind.False:
                    return SideHex;
                case TokenKind.IntLiteral:
                case TokenKind.FloatLiteral:
                    return NumberHex;
                case TokenKind.StringLiteral:
                    return StringHex;
                case TokenKind.Identifier:
                    if ((previous == null || tok.PrecededByNewLine) && next != null && next.kind == TokenKind.Identifier && !next.PrecededByNewLine)
                    {
                        // The in / out / link row keywords, in the State view's role colors.
                        if (tok.text == "link") return LinkHex;
                        if (tok.text == "in") return NumberHex;
                        if (tok.text == "out") return StringHex;
                    }
                    if (tok.text == TypeChecker.ProgressName || tok.text == "in") return KeywordHex; // the built-in 'prog', for (x in list)
                    if (previous != null && previous.kind == TokenKind.Wait && Parser.IsWaitForm(tok.text)) return KeywordHex; // wait until / all / any
                    if (LanguageSchema.IsGenericName(tok.text)) return tok.text == "pair" ? ValueTypeHex : TypeHex;
                    if (schema != null && schema.FindType(tok.text) is TinyType type) return TypeHexOf(type);
                    if (next != null && next.kind == TokenKind.OpenParen) return FunctionHex;
                    return VariableHex;
                default:
                    return PlainHex;
            }
        }
    }
}
