using System.Collections.Generic;
using System.Text;
using Tiny.Compiler;
using UnityEditor;
using UnityEngine;
using Unity.Scripting.LifecycleManagement;

namespace Tiny.Editor
{
    /// <summary>Fonts, colors and syntax highlighting of the TinyLang code box.</summary>
    [NoAutoStaticsCleanup]
    static class CodeStyles
    {
        static Font _font;
        static GUIStyle _code, _codeInput, _gutter, _cell, _summary;
        static bool _pro;

        public static bool Pro => EditorGUIUtility.isProSkin;

        static Color Hex(string hex) => ColorUtility.TryParseHtmlString(hex, out Color c) ? c : Color.magenta;

        // Palette (dark skin / light skin), close to the mockups.
        public static string KeywordHex => Pro ? "#C586C0" : "#AF00DB";
        public static string TypeHex => Pro ? "#4EC9B0" : "#267F99";
        public static string FunctionHex => Pro ? "#DCDCAA" : "#795E26";
        public static string VariableHex => Pro ? "#9CDCFE" : "#001080";
        public static string NumberHex => Pro ? "#B5CEA8" : "#098658";
        public static string StringHex => Pro ? "#CE9178" : "#A31515";
        public static string CommentHex => Pro ? "#6A9955" : "#008000";
        public static string RefHex => Pro ? "#C586C0" : "#AF00DB";
        public static string SideHex => Pro ? "#569CD6" : "#0000FF";
        public static string PlainHex => Pro ? "#D4D4D4" : "#1E1E1E";

        public static Color BoxBackground => Pro ? new Color(0.13f, 0.13f, 0.13f) : new Color(0.97f, 0.97f, 0.97f);
        public static Color Muted => Pro ? new Color(0.55f, 0.55f, 0.55f) : new Color(0.4f, 0.4f, 0.4f);
        public static Color ErrorColor => Pro ? new Color(1f, 0.35f, 0.35f) : new Color(0.8f, 0.1f, 0.1f);
        public static Color WarningColor => Pro ? new Color(1f, 0.75f, 0.25f) : new Color(0.7f, 0.45f, 0f);
        public static Color RunningTint => Pro ? new Color(0.55f, 0.85f, 0.35f) : new Color(0.2f, 0.55f, 0.1f);
        public static Color PausedTint => Pro ? new Color(0.95f, 0.85f, 0.3f) : new Color(0.65f, 0.5f, 0f);

        /// <summary>How many characters wide a tab is drawn in the code box.</summary>
        public const int TabWidth = 2;

        static void Ensure()
        {
            if (_code != null && _pro == Pro && _font != null) return;
            _pro = Pro;
            if (_font == null)
                _font = Font.CreateDynamicFontFromOSFont(new[] { FontName, "Consolas", "Cascadia Mono", "Menlo", "DejaVu Sans Mono", "Courier New" }, FontSize);

            _code = new GUIStyle(EditorStyles.label)
            {
                font = _font,
                fontSize = FontSize,
                richText = true,
                wordWrap = false,
                clipping = TextClipping.Clip,
                alignment = TextAnchor.UpperLeft,
                padding = new RectOffset(4, 4, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                border = new RectOffset(0, 0, 0, 0),
            };
            _code.normal.textColor = Hex(PlainHex);

            // The real TextArea: the same metrics, but its text is invisible (the highlighted label behind shows it).
            _codeInput = new GUIStyle(_code) { richText = false };
            foreach (GUIStyleState s in new[] { _codeInput.normal, _codeInput.focused, _codeInput.hover, _codeInput.active,
                         _codeInput.onNormal, _codeInput.onFocused, _codeInput.onHover, _codeInput.onActive })
            {
                s.textColor = Color.clear;
                s.background = null;
            }

            _gutter = new GUIStyle(_code) { alignment = TextAnchor.UpperRight, richText = false, padding = new RectOffset(0, 6, 0, 0) };
            _gutter.normal.textColor = Muted;

            _cell = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleRight, clipping = TextClipping.Clip, padding = new RectOffset(4, 6, 0, 0) };
            _summary = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleRight, clipping = TextClipping.Clip };
            _summary.normal.textColor = Muted;
        }

        public static GUIStyle Code { get { Ensure(); return _code; } }
        public static GUIStyle CodeInput { get { Ensure(); return _codeInput; } }
        public static GUIStyle Gutter { get { Ensure(); return _gutter; } }
        public static GUIStyle Cell { get { Ensure(); return _cell; } }
        public static GUIStyle Summary { get { Ensure(); return _summary; } }

        // ---- Font settings (Preferences > TinyLang), kept in EditorPrefs ---------------------------

        const string FontPref = "TinyLang.CodeFont";
        const string FontSizePref = "TinyLang.CodeFontSize";
        /// <summary>The JetBrains Mono that ships with TinyLang (Assets/TinyLang/Unity), listed under this name.</summary>
        public const string BundledFontName = "JetBrains Mono (TinyLang)";
        const string BundledFontGuid = "31fed17c66e0ff44790a5dcb842769a8";
        public const string DefaultFontName = BundledFontName;

        /// <summary>The bundled font asset, found by its GUID so moving the file keeps it; null if it is gone.</summary>
        public static Font BundledFont
        {
            get
            {
                string path = AssetDatabase.GUIDToAssetPath(BundledFontGuid);
                return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Font>(path);
            }
        }
        public const int DefaultFontSize = 14;
        public const int MinFontSize = 8, MaxFontSize = 40;

        /// <summary>The code font: the bundled one or an installed OS font (a missing one falls back to Consolas and the like).</summary>
        public static string FontName
        {
            get => EditorPrefs.GetString(FontPref, DefaultFontName);
            set
            {
                EditorPrefs.SetString(FontPref, string.IsNullOrEmpty(value) ? DefaultFontName : value);
                Reload();
            }
        }

        public static int FontSize
        {
            get => Mathf.Clamp(EditorPrefs.GetInt(FontSizePref, DefaultFontSize), MinFontSize, MaxFontSize);
            set
            {
                EditorPrefs.SetInt(FontSizePref, Mathf.Clamp(value, MinFontSize, MaxFontSize));
                Reload();
            }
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
            _pitch = Mathf.Abs(p - Mathf.Round(p)) < 0.02f ? Mathf.Round(p) : p;
        }

        /// <summary>The distance between two line starts, from the caret positions of a 41-line text.</summary>
        static float MeasurePitch(GUIStyle style)
        {
            const int n = 40;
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
            List<Token> tokens = Lexer.Tokenize(code, new DiagnosticBag());
            var sb = new StringBuilder(code.Length * 2);
            int pos = 0;
            for (int t = 0; t < tokens.Count; t++)
            {
                Token tok = tokens[t];
                if (tok.Kind == TokenKind.EndOfFile || tok.Kind == TokenKind.NewLine ||
                    tok.Kind == TokenKind.Indent || tok.Kind == TokenKind.Dedent) continue;
                if (tok.Span.Start > pos) AppendGap(sb, code, pos, tok.Span.Start);
                string text = code.Substring(tok.Span.Start, tok.Span.Length);
                sb.Append(Colored(text, ColorOf(tok, t + 1 < tokens.Count ? tokens[t + 1] : null, schema)));
                pos = tok.Span.End;
            }
            if (pos < code.Length) AppendGap(sb, code, pos, code.Length);
            return sb.ToString();
        }

        /// <summary>Whitespace, comments and characters the lexer skipped.</summary>
        static void AppendGap(StringBuilder sb, string code, int from, int to)
        {
            int i = from;
            while (i < to)
            {
                int comment = code.IndexOf("//", i, to - i, System.StringComparison.Ordinal);
                if (comment < 0)
                {
                    sb.Append(Colored(code.Substring(i, to - i), PlainHex));
                    return;
                }
                if (comment > i) sb.Append(Colored(code.Substring(i, comment - i), PlainHex));
                int end = code.IndexOf('\n', comment);
                if (end < 0 || end > to) end = to;
                sb.Append(Colored(code.Substring(comment, end - comment), CommentHex));
                i = end;
            }
        }

        static string ColorOf(Token tok, Token next, LanguageSchema schema)
        {
            switch (tok.Kind)
            {
                case TokenKind.If:
                case TokenKind.Else:
                case TokenKind.While:
                case TokenKind.For:
                case TokenKind.Fork:
                    return KeywordHex;
                case TokenKind.True:
                case TokenKind.False:
                    return SideHex;
                case TokenKind.IntLiteral:
                case TokenKind.FloatLiteral:
                    return NumberHex;
                case TokenKind.StringLiteral:
                    return StringHex;
                case TokenKind.Ref:
                    return RefHex;
                case TokenKind.Identifier:
                    if (schema != null && schema.FindType(tok.Text) != null) return TypeHex;
                    if (next != null && next.Kind == TokenKind.OpenParen) return FunctionHex;
                    return VariableHex;
                default:
                    return PlainHex;
            }
        }
    }
}
