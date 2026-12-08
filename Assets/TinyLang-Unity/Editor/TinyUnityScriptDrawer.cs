using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Tiny.Compiler;
using Tiny.Runtime;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using ObjectPicker;
using Unity.Scripting.LifecycleManagement;

namespace Tiny.Editor
{
    /// <summary>
    /// The Inspector of TinyUnityMethod / TinyUnityCoroutine fields (design doc, section 4): a foldout header with
    /// the language, signature and state glyph; a control bar; one box with the code (its [In] / [Out]
    /// rows are lines of it), a gutter with line numbers and the pointer, and a value column; a resize
    /// grip; and an error panel that appears only when there is something to report.
    /// </summary>
    [CustomPropertyDrawer(typeof(TinyUnityScript), true)]
    [NoAutoStaticsCleanup]
    public sealed class TinyUnityScriptDrawer : PropertyDrawer
    {
        const float Pad = 4;
        /// <summary>The pointer column (▶), between the breakpoints and the numbers: never over a number.</summary>
        const float PointerWidth = 14;
        /// <summary>The breakpoint column, left of the line numbers and the pointer.</summary>
        const float BreakWidth = 14;
        /// <summary>Moves the breakpoint dots, the pointers and the value fields onto the text's middle.</summary>
        const float RowNudge = -1;

        /// <summary>The line numbers' column: as wide as the highest number's digits, in the code font.</summary>
        static float NumberWidth(int lineCount)
        {
            int digits = Mathf.Max(1, lineCount).ToString(CultureInfo.InvariantCulture).Length;
            // CalcSize includes the gutter style's right padding.
            return CodeStyles.Gutter.CalcSize(new(new string('0', digits))).x + 2;
        }
        /// <summary>The pointer and number columns.</summary>
        static float GutterWidth(int lineCount) => PointerWidth + NumberWidth(lineCount);
        /// <summary>Everything left of the code: the breakpoint column and the gutter.</summary>
        static float LeftWidth(int lineCount) => BreakWidth + GutterWidth(lineCount);
        const float Spacing = 2;
        const float ButtonHeight = 20;
        const int MinLines = 3;
        const int MaxLines = 200;

        static float Line => EditorGUIUtility.singleLineHeight;
        static float CodeLine => CodeStyles.LineHeight;

        sealed class State
        {
            public Vector2 Scroll;
            public List<KeyValuePair<string, string>> LastRefs; // (name, type) of the last good compile
            public bool EditedHere;
            public int DragStartLines;
            public Vector2 DragStart;
            public float DragStartValueWidth;
            public bool GripDragging;
            // The focused code area's caret and selection in the last pass.
            public int Cursor, Select;
            // Where the caret goes after the undo or redo just made of one of this field's edits (-1: none).
            public int UndoCursor = -1, UndoSelect;
            // Undo grouping of code edits (see RecordCodeEdit).
            public int BurstGroup = -1;
            public double BurstTime;
            public EditKind BurstKind;
            public int BurstEnd;
            public int SeenUndo;
            public bool BurstSingle;
            // The breakpoint-column line under the mouse in the last pass (0: none).
            public int BreakHover;
            // The same for the pointer column (with the numbers).
            public int PointerHover;
            // The mouse left the window (until it moves in it again).
            public bool MouseOut;
            // Horizontal scroll of the code: shown when the longest line is wider than the code column.
            public bool HScrollShown;
            public float HScroll, HScrollView, HScrollContent;
            public int HScrollCaret = -1;
            // The caret and text the vertical scroll last followed (see DrawCode).
            public int VScrollCaret = -1;
            public string VScrollText;
            // The identifiers of the code (see IdentifiersOf), and the one under the mouse (null: none).
            public List<Occurrence> Identifiers;
            public string IdentifiersOf;
            public string HoverName;
            // Find / replace (Ctrl+F / Ctrl+H): the bar above the code box, and its current match.
            public bool FindOpen, ReplaceOpen, MatchCase, WholeWord;
            public string FindText = "", ReplaceText = "";
            public int FindCurrent;
            // Pick the current match from the caret; scroll it into view; focus the find field (all in the next pass).
            public bool FindFromCaret, FindReveal, FocusFind;
            // A selection to put in the code once it has focus again (after the bar closes); -1: none.
            public int SelectStart = -1, SelectEnd;
            // Word wrap: the rows of each line, measured for this text, width and font size.
            public RowMap Rows;
            public string RowsText;
            public float RowsWidth;
            public int RowsFont;
        }

        /// <summary>An identifier in the code: its name, its span in the display text and its line (1-based).</summary>
        struct Occurrence
        {
            public string Name;
            public int Start, End, Line;
            /// <summary>The start in the code (where a tab is one character).</summary>
            public int CodeStart;
        }

        /// <summary>Where each code line starts in screen rows: one row per line, more for a wrapped line.</summary>
        sealed class RowMap
        {
            /// <summary>Start[i]: the first row of line i + 1; Start[LineCount]: the number of rows.</summary>
            public readonly int[] Start;
            public RowMap(int[] start) => Start = start;
            public int LineCount => Start.Length - 1;
            public int Total => Start[LineCount];
            public float Top(int line) => Start[Mathf.Clamp(line - 1, 0, LineCount)] * CodeLine;

            /// <summary>The line (1-based) that holds the row; the last line for rows below the code.</summary>
            public int LineAtRow(int row)
            {
                int lo = 0, hi = LineCount - 1;
                while (lo < hi)
                {
                    int mid = (lo + hi + 1) / 2;
                    if (Start[mid] <= row) lo = mid;
                    else hi = mid - 1;
                }
                return lo + 1;
            }

            /// <summary>The line (1-based) at a y in the code, 0 below the last row.</summary>
            public int LineAt(float y)
            {
                int row = Mathf.FloorToInt(y / CodeLine);
                return row < 0 || row >= Total ? 0 : LineAtRow(row);
            }
        }

        static RowMap _plainRows;

        static RowMap PlainRows(int lineCount)
        {
            if (_plainRows == null || _plainRows.LineCount != lineCount)
            {
                int[] start = new int[lineCount + 1];
                for (int i = 0; i <= lineCount; i++) start[i] = i;
                _plainRows = new(start);
            }
            return _plainRows;
        }

        /// <summary>The field's rows: measured when word wrap is on (see <see cref="MeasureRows"/>), one per line otherwise.</summary>
        static RowMap RowsOf(State s, Model m)
        {
            if (!CodeStyles.WordWrap || s.Rows == null) return PlainRows(m.CodeLineCount);
            // The code changed (an edit in the last pass): measured again at once, at the last measured width. Falling
            // back to one row per line until the next Repaint made the content shorter for a pass, and the scroll
            // view clamped the scroll to it: near the end of a long script the view jumped up with every new line.
            if (s.RowsText != m.Display)
            {
                s.Rows = MeasureRows(m.Display, m.CodeLineCount, s.RowsWidth, CodeStyles.CodeEdit(true));
                s.RowsText = m.Display;
            }
            return s.Rows;
        }

        /// <summary>The row of each line start, from the wrapped TextArea's own layout.</summary>
        static RowMap MeasureRows(string display, int lineCount, float width, GUIStyle style)
        {
            int[] start = new int[lineCount + 1];
            var content = new GUIContent(display);
            var rect = new Rect(0, 0, width, 100000);
            float y0 = style.GetCursorPixelPosition(rect, content, 0).y;
            int Row(int index) => Mathf.RoundToInt((style.GetCursorPixelPosition(rect, content, index).y - y0) / CodeLine);
            int line = 0;
            for (int i = 0; i < display.Length && line < lineCount - 1; i++)
            {
                if (display[i] != '\n') continue;
                line++;
                start[line] = Mathf.Max(start[line - 1] + 1, Row(i + 1));
            }
            for (int l = line + 1; l < lineCount; l++) start[l] = start[l - 1] + 1;
            start[lineCount] = Mathf.Max(start[lineCount - 1] + 1, Row(display.Length) + 1);
            return new(start);
        }

        static readonly Dictionary<string, State> States = new();

        static State StateOf(SerializedProperty p)
        {
            // A SerializedObject disposed in the middle of a GUI pass (the Inspector was rebuilt) has no target.
            Object target = null;
            try { target = p.serializedObject.targetObject; }
            catch (NullReferenceException) { }
            if (target == null) return new();
            string key = target.GetEntityId() + "/" + p.propertyPath;
            if (!States.TryGetValue(key, out State s)) States[key] = s = new();
            return s;
        }

        enum ItemKind { Error, Warning, Orphan }

        sealed class PanelItem
        {
            public ItemKind Kind;
            public string Text;
            public int OrphanIndex = -1;
        }

        /// <summary>Everything the drawer needs for one frame.</summary>
        sealed class Model
        {
            public TinyUnityScript Field;
            public CompiledScript Script;
            public CompileResult Result;
            public string SignatureError;
            public TinyType[] InTypes, OutTypes;
            /// <summary>The C# tuple element names of the signature (null where a value has none).</summary>
            public string[] InNames, OutNames;
            public string Code;
            /// <summary>The code as the code box edits it: every tab as two no-break spaces (see <see cref="ToDisplay"/>).</summary>
            public string Display;
            public Execution Run; // the last run, if it belongs to the current compiled script
            public readonly List<PanelItem> Panel = new();
            public readonly Dictionary<int, VariableDeclaration> DeclarationsByLine = new();
            public readonly Dictionary<int, HeaderRow> RowsByLine = new();
            public int CodeLineCount;

            public bool HasErrors => SignatureError != null || (Result != null && !Result.Success);
            /// <summary>A TinyUnityMethod run in the Inspector only exists between steps, so it is always paused.</summary>
            public bool Paused => Run != null && Run.Status == ExecutionStatus.Running && (Field.Script.Kind == ScriptKind.Method || Run.IsPaused);
            public bool Running => Run != null && Run.Status == ExecutionStatus.Running && !Paused;
            public bool Active => Run != null && Run.Status == ExecutionStatus.Running;
            /// <summary>A paused run whose code no longer compiles: it can only be stopped.</summary>
            public Execution Broken;
        }

        // ---- Model ----------------------------------------------------------------------------

        Model Build(SerializedProperty property)
        {
            if (!(PropertyUtil.GetTargetObject(property) is TinyUnityScript field)) return null;
            var m = new Model { Field = field };

            if (field.RowsNeedSync(fieldInfo))
            {
                Object target = property.serializedObject.targetObject;
                Undo.RecordObject(target, "Add TinyLang signature rows");
                field.SyncRows(fieldInfo);
                EditorUtility.SetDirty(target);
                if (PrefabUtility.IsPartOfPrefabInstance(target)) PrefabUtility.RecordPrefabInstancePropertyModifications(target);
                property.serializedObject.Update();
            }

            field.Script.TryGetSignature(out m.InTypes, out m.OutTypes, out _);
            try { TupleShape.ReadNames(fieldInfo, field.Script.InputShape, field.Script.OutputShape, out m.InNames, out m.OutNames); }
            catch (Exception) { m.InNames = m.OutNames = null; }
            m.Script = field.Script.GetCompiled();
            m.Result = field.Script.LastCompileResult;
            m.SignatureError = field.Script.SignatureError;
            m.Code = field.Code ?? "";
            m.Display = ToDisplay(m.Code);
            m.CodeLineCount = 1;
            foreach (char c in m.Code) if (c == '\n') m.CodeLineCount++;

            Execution run = field.Script.Execution;
            // A run (paused, or only its values) follows edited code as soon as it compiles again (spec 5.3).
            if (run != null && m.Script != null && run.Program != m.Script)
                run = field.Script.GetExecution(m.Script);
            if (run != null && m.Script != null && run.Program == m.Script) m.Run = run;
            // While the code doesn't compile, the run waits (paused) on its old version.
            if (run != null && m.Script == null && run.Status == ExecutionStatus.Running) m.Broken = run;

            if (m.Result != null)
            {
                CollectDeclarations(m.Result.Script.Statements, m);
                foreach (HeaderRow row in m.Result.Script.Header)
                    if (row.Symbol != null && !m.RowsByLine.ContainsKey(row.Span.Line)) m.RowsByLine[row.Span.Line] = row;
            }
            BuildPanel(m);
            return m;
        }

        static void CollectDeclarations(List<Statement> statements, Model m)
        {
            foreach (Statement s in statements) CollectDeclarations(s, m);
        }

        static void CollectDeclarations(Statement s, Model m)
        {
            switch (s)
            {
                case VariableDeclaration d:
                    int line = d.Span.Line;
                    if (!m.DeclarationsByLine.ContainsKey(line)) m.DeclarationsByLine[line] = d;
                    if (d.Initializer is ForkExpression f && f.Body != null) CollectDeclarations(f.Body.Statements, m);
                    break;
                case IfStatement i:
                    foreach (IfBranch b in i.Branches) CollectDeclarations(b.Body.Statements, m);
                    if (i.Else != null) CollectDeclarations(i.Else.Statements, m);
                    break;
                case WhileStatement w:
                    CollectDeclarations(w.Body.Statements, m);
                    break;
                case ForStatement fo:
                    if (fo.Initializer != null) CollectDeclarations(fo.Initializer, m);
                    if (fo.Body != null) CollectDeclarations(fo.Body.Statements, m);
                    break;
                case ExpressionStatement e when e.Expression is ForkExpression fe && fe.Body != null:
                    CollectDeclarations(fe.Body.Statements, m);
                    break;
                case Assignment a when a.Value is ForkExpression fa && fa.Body != null:
                    CollectDeclarations(fa.Body.Statements, m);
                    break;
            }
        }

        void BuildPanel(Model m)
        {
            if (m.SignatureError != null) m.Panel.Add(new()
	            { Kind = ItemKind.Error, Text = m.SignatureError });
            if (m.Result != null)
            {
                foreach (Diagnostic d in m.Result.Diagnostics)
                    m.Panel.Add(new()
                    {
                        Kind = d.IsError ? ItemKind.Error : ItemKind.Warning,
                        Text = "Line " + d.Line + ": " + d.Message,
                    });

                var declared = new HashSet<string>(m.Result.Refs.Select(v => v.Name));
                IReadOnlyList<TinyRef> refs = m.Field.Refs;
                for (int i = 0; i < refs.Count; i++)
                {
                    TinyRef r = refs[i];
                    if (string.IsNullOrEmpty(r.name) || declared.Contains(r.name)) continue;
                    string obj = r.value != null ? $" ({r.value.name})" : r.items is { Count: > 0 } ? $" ({r.items.Count} items)" : "";
                    m.Panel.Add(new()
	                    { Kind = ItemKind.Orphan, Text = $"Orphaned [Ref] '{r.name}'{obj}: no line declares it", OrphanIndex = i });
                }
            }
            if (m.Run != null && m.Run.Status == ExecutionStatus.Failed && m.Run.Error != null)
                m.Panel.Add(new()
	                { Kind = ItemKind.Error, Text = "Runtime error, Line " + m.Run.Error.Line + ": " + m.Run.Error.message });
        }

        // ---- Height ---------------------------------------------------------------------------

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (property.serializedObject.isEditingMultipleObjects) return Line * 2 + Spacing;
            Model m = Build(property);
            if (m == null) return Line;
            // The errors (not the warnings) stay visible when the field is folded.
            if (!property.isExpanded) return Line + (MessageBoxHeight(m, true) > 0 ? Spacing + MessageBoxHeight(m, true) + Spacing : 0);
            State s = StateOf(property);
            return Line + Spacing + ButtonHeight + Spacing + FindHeight(s) + BoxHeight(m, s) + PanelHeight(m) + Spacing;
        }

        static int VisibleLines(Model m) => Mathf.Clamp(m.Field.VisibleLines, MinLines, MaxLines);

        static readonly System.Reflection.PropertyInfo CurrentView =
            typeof(EditorWindow).Assembly.GetType("UnityEditor.GUIView")?.GetProperty("current",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);

        /// <summary>
        /// True in an editor view's own OnGUI. Unity also calls the drawer to look up tooltips, outside any
        /// view: there nothing may be repainted, and layout state isn't updated.
        /// </summary>
        static bool InEditorView => CurrentView == null || CurrentView.GetValue(null) != null;

        static void RepaintView()
        {
            if (InEditorView) HandleUtility.Repaint();
        }

        static float BoxHeight(Model m, State s) => Pad + VisibleLines(m) * CodeLine + (s.HScrollShown ? HScrollHeight : 0) + Pad;

        /// <summary>The horizontal scrollbar under the code, shown when a line is longer than the code column.</summary>
        const float HScrollHeight = 12;

        /// <summary>Whether the messages box shows the item: errors always, warnings only when not errorsOnly.</summary>
        static bool Shown(PanelItem i, bool errorsOnly) => errorsOnly ? i.Kind == ItemKind.Error : i.Kind != ItemKind.Orphan;

        static int MessageCount(Model m, bool errorsOnly = false) => m.Panel.Count(i => Shown(i, errorsOnly));
        static int OrphanCount(Model m) => m.Panel.Count(i => i.Kind == ItemKind.Orphan);

        const string MessagesCollapsedPref = "TinyLang.MessagesCollapsed";

        /// <summary>The errors and warnings box shows one summary line (for every field, kept between sessions).</summary>
        static bool MessagesCollapsed
        {
            get => EditorPrefs.GetBool(MessagesCollapsedPref, false);
            set => EditorPrefs.SetBool(MessagesCollapsedPref, value);
        }

        /// <summary>The errors and warnings box: one line (in the default editor font) per message, one when collapsed.</summary>
        static float MessageBoxHeight(Model m, bool errorsOnly = false)
        {
            int n = MessageCount(m, errorsOnly);
            int lines = n > 1 && MessagesCollapsed ? 1 : n;
            return n == 0 ? 0 : lines * CodeStyles.MessageLineHeight + Pad * 2;
        }

        static float PanelHeight(Model m)
        {
            float h = MessageBoxHeight(m) > 0 ? Spacing + MessageBoxHeight(m) : 0;
            int orphans = OrphanCount(m);
            if (orphans > 0) h += Spacing + orphans * (Line + 1);
            return h > 0 ? h + Spacing : 0;
        }

        // ---- Drawing --------------------------------------------------------------------------

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            try
            {
                if (property.serializedObject.isEditingMultipleObjects)
                {
                    EditorGUI.LabelField(new(position.x, position.y, position.width, Line), label);
                    EditorGUI.HelpBox(new(position.x, position.y + Line, position.width, Line), "TinyLang fields can't be edited on several objects at once", MessageType.None);
                    return;
                }

                Model m = Build(property);
                var headerRect = new Rect(position.x, position.y, position.width, Line);
                property.isExpanded = EditorGUI.Foldout(headerRect, property.isExpanded, label, true);
                if (m == null) return;
                DrawSummary(headerRect, m);
                if (!property.isExpanded)
                {
                    float h = MessageBoxHeight(m, true);
                    if (h > 0)
                    {
                        int folded = EditorGUI.indentLevel;
                        Rect r = EditorGUI.IndentedRect(new(position.x, position.y + Line + Spacing, position.width, h));
                        EditorGUI.indentLevel = 0;
                        try { DrawMessages(r, m, true); }
                        finally { EditorGUI.indentLevel = folded; }
                    }
                    return;
                }

                int indent = EditorGUI.indentLevel;
                Rect body = EditorGUI.IndentedRect(new(position.x, position.y + Line + Spacing, position.width, position.height - Line - Spacing));
                EditorGUI.indentLevel = 0;
                try
                {
                    MaintainRefs(property, m);
                    float y = body.y;
                    DrawControls(new(body.x, y, body.width, ButtonHeight), property, m);
                    y += ButtonHeight + Spacing;
                    float findHeight = FindHeight(StateOf(property));
                    DrawFind(new(body.x, y, body.width, findHeight), property, m);
                    y += findHeight;
                    float boxHeight = BoxHeight(m, StateOf(property));
                    DrawBox(new(body.x, y, body.width, boxHeight), property, m);
                    y += boxHeight + Spacing;
                    DrawPanel(new(body.x, y, body.width, PanelHeight(m)), property, m);
                }
                finally
                {
                    EditorGUI.indentLevel = indent;
                }
            }
            finally
            {
                if (_undoExit)
                {
                    // After an undo the property may be disposed: only the property stack must be popped.
                    _undoExit = false;
                    try { EditorGUI.EndProperty(); }
                    catch (Exception ex) when (!(ex is ExitGUIException)) { }
                }
                else EditorGUI.EndProperty();
            }
        }

        /// <summary>Set while a GUI pass ends early because of an undo or redo made in it.</summary>
        static bool _undoExit;

        /// <summary>
        /// "float attack, float armor → float": each type, then the C# tuple element's name when it has
        /// one. The arrow is always there: "→ float total" with no inputs, "string name, int count →" with no outputs.
        /// </summary>
        static string Signature(Model m)
        {
            string types(TinyType[] ts, string[] names) => ts == null ? "?" : string.Join(", ", ts.Select((t, i) =>
            {
                string type = t == null ? "?" : t.Name;
                string name = names != null && i < names.Length ? names[i] : null;
                return string.IsNullOrEmpty(name) ? type : type + " " + name;
            }));
            string ins = types(m.InTypes, m.InNames), outs = types(m.OutTypes, m.OutNames);
            return ((ins.Length > 0 ? ins + " " : "") + "→" + (outs.Length > 0 ? " " + outs : ""));
        }

        /// <summary>The header line: the language and the kind ("UniLang · Method"), then the state icon.</summary>
        /// <remarks>
        /// The state: ❌ with errors; a plain ✓ when it compiles and no run goes; while a run is paused
        /// (or has a pointer set by hand) a yellow, while it runs a blue, play button at the end.
        /// </remarks>
        void DrawSummary(Rect headerRect, Model m)
        {
            bool active = !m.HasErrors && (m.Paused || m.Running);
            string glyph = m.HasErrors ? " · ❌" : active ? "" : " · ✓";

            string lang;
            try { lang = m.Field.Script.Language.DisplayName; }
            catch (Exception) { lang = m.Field.Script.LanguageType.Name; }
            string text = lang + (m.Field.Script.Kind == ScriptKind.Coroutine ? " · Coroutine" : " · Method") + glyph;

            float x = headerRect.x + EditorGUIUtility.labelWidth;
            float right = headerRect.xMax;
            if (active)
            {
                // The Control row's Play button in small: the state colour with the play icon, and the main
                // code's 'prog' after it as text once it is above 0%.
                int percent = m.Script?.script != null && m.Script.script.UsesProgress
                    ? Mathf.FloorToInt(Mathf.Clamp01(float.IsNaN(m.Run.Progress) ? 0 : m.Run.Progress) * 100 + 1e-4f) : 0;
                var percentText = new GUIContent(percent > 0 ? percent + "%" : "");
                float textWidth = percent > 0 ? HeaderPercent.CalcSize(percentText).x : 0;
                float h = Mathf.Round(headerRect.height - 2), s = Mathf.Min(16, h - 2);
                float w = percent > 0 ? Mathf.Round(4 + s + 2 + textWidth + 5) : h + 6;
                var mark = new Rect(Mathf.Round(right - w), Mathf.Round(headerRect.y + (headerRect.height - h) / 2), w, h);
                if (Event.current.type == EventType.Repaint)
                {
                    GUI.DrawTexture(mark, Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0,
                        m.Paused ? CommandPaused : CommandOn, 0, CommandRadius);
                    Texture icon = Icon("PlayButton", null).image;
                    float iconX = percent > 0 ? mark.x + 4 : mark.x + (w - s) / 2;
                    if (icon != null) GUI.DrawTexture(new(iconX, mark.y + (h - s) / 2, s, s), icon, ScaleMode.ScaleToFit);
                    if (percent > 0) HeaderPercent.Draw(new(iconX + s + 2, mark.y, textWidth, h), percentText, false, false, false, false);
                }
                GUI.Label(mark, new GUIContent("", (m.Paused ? "Paused" : "Running") + (percent > 0 ? ", prog " + percent + "%" : "")));
                right = mark.x - 4;
            }
            GUI.Label(new(x, headerRect.y, Mathf.Max(0, right - x), headerRect.height), new GUIContent(text, m.Field.Script.LanguageType.FullName), CodeStyles.Summary);
        }

        static GUIStyle _headerPercent;
        static bool _headerPercentPro;

        /// <summary>The header mark's percentage, in the command buttons' text colour.</summary>
        static GUIStyle HeaderPercent
        {
            get
            {
                if (_headerPercent == null || _headerPercentPro != EditorGUIUtility.isProSkin)
                {
                    _headerPercentPro = EditorGUIUtility.isProSkin;
                    _headerPercent = new(CommandContent) { alignment = TextAnchor.MiddleLeft, fontSize = 11 };
                }
                return _headerPercent;
            }
        }

        // ---- Controls -------------------------------------------------------------------------

        // One joined group of narrow buttons: Play / Pause (one button: Play from the pointer, or from
        // the top when there is none; Pause while it goes), Step, Stop (ends the run and clears the
        // pointers, the values stay), Reset (the values back to default too). Then, apart, Word wrap.
        const float CommandWidth = 30;

        void DrawControls(Rect r, SerializedProperty property, Model m)
        {
            bool compiled = m.Script != null;
            bool running = m.Running;
            bool coroutine = m.Field.Script.Kind == ScriptKind.Coroutine;
            // Whole pixels, so the 1 px gaps between the joined buttons all look the same.
            float y = Mathf.Round(r.y), h = Mathf.Round(r.height), x = Mathf.Round(r.x);

            if (running)
            {
                // Running: the pause icon on blue.
                if (Command(new(x, y, CommandWidth, h), CommandStyle.Left, "PauseButton", "Pause", true, true))
                    m.Run.Pause();
            }
            // Paused (or a pointer set by hand): the play arrow on yellow; clicking plays on from the pointer.
            else if (Command(new(x, y, CommandWidth, h), CommandStyle.Left, "PlayButton",
                         m.Paused ? "Play on from the pointer, with the [In] values" : "Play from the top, with the [In] values", compiled, m.Paused, true))
                Act(property, m, run =>
                {
                    // A run with a pointer (paused, or set by hand) plays on from it; otherwise it starts from the top.
                    run.Resume();
                    if (!coroutine) run.RunToEnd();
                    else
                    {
                        m.Field.StartTicking(null);
                        if (!run.IsPaused) TinyRunner.TickRun(run, 0);
                    }
                });
            x += CommandWidth;

            if (Command(new(x, y, CommandWidth, h), CommandStyle.Mid, "StepButton", m.Active ? "Step: run one statement (a wait ends at once)" : "Step: start and stop before the first statement", compiled, false))
                Act(property, m, run =>
                {
                    if (run.Status != ExecutionStatus.Running)
                    {
                        run.StartDebug();
                        run.Pause();
                        if (coroutine) m.Field.StartTicking(null);
                        return;
                    }
                    run.Pause();
                    run.Step();
                });
            x += CommandWidth;

            if (Command(new(x, y, CommandWidth, h), CommandStyle.Mid, "StopButton", "Stop: end the run and clear the pointers (the values stay)", true, false))
                (m.Run != null && m.Active ? m.Run : m.Broken)?.Stop();
            x += CommandWidth;

            if (Command(new(x, y, CommandWidth, h), CommandStyle.Right, new("↺", "Reset: stop, clear the pointers, and put every value back to its default"), m.Run != null, false))
            {
                m.Field.Script.Reset();
                GUI.changed = true;
            }
            x += CommandWidth + 6;

            bool wrap = CodeStyles.WordWrap;
            if (Command(new(x, y, CommandWidth, h), CommandStyle.Single, new("↩", "Word wrap: " + (wrap ? "on" : "off") + " (for every field; also in Preferences > TinyLang)"), true, false, toggled: wrap))
            {
                CodeStyles.WordWrap = !wrap;
                UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            }
            x += CommandWidth + 8;

            // The method signature, at the end of the row.
            bool noIn = m.InTypes != null && m.InTypes.Length == 0, noOut = m.OutTypes != null && m.OutTypes.Length == 0;
            string tip = "Method Signature: " + (noIn && noOut ? "No input and no output params"
                : noIn ? "No input params"
                : noOut ? "No output params"
                : "Input & output params");
            GUI.Label(new(x, y, Mathf.Max(0, r.xMax - x), h), new GUIContent(Signature(m), tip), CodeStyles.Summary);
        }

        enum CommandStyle { Left, Mid, Right, Single }

        // The colors of Unity's main toolbar Play / Pause / Step buttons. The built-in AppCommand
        // styles draw darker in the Inspector than on the toolbar, so the buttons are drawn here.
        static Color CommandNormal => EditorGUIUtility.isProSkin ? new Color32(80, 80, 80, 255) : new Color32(228, 228, 228, 255);
        static Color CommandHover => EditorGUIUtility.isProSkin ? new Color32(90, 90, 90, 255) : new Color32(236, 236, 236, 255);
        static Color CommandDisabled => EditorGUIUtility.isProSkin ? new Color32(58, 58, 58, 255) : new Color32(210, 210, 210, 255);
        static Color CommandPressed => EditorGUIUtility.isProSkin ? new Color32(66, 66, 66, 255) : new Color32(200, 200, 200, 255);
        static Color CommandOn => EditorGUIUtility.isProSkin ? new Color32(70, 96, 124, 255) : new Color32(150, 195, 251, 255);
        static Color CommandOnHover => EditorGUIUtility.isProSkin ? new Color32(82, 110, 140, 255) : new Color32(166, 206, 255, 255);
        static Color CommandOnPressed => EditorGUIUtility.isProSkin ? new Color32(58, 80, 104, 255) : new Color32(124, 172, 232, 255);
        // The paused (yellow) "on" look of the Play button.
        static Color CommandPaused => EditorGUIUtility.isProSkin ? new Color32(124, 106, 40, 255) : new Color32(250, 222, 120, 255);
        static Color CommandPausedHover => EditorGUIUtility.isProSkin ? new Color32(138, 119, 50, 255) : new Color32(255, 230, 145, 255);
        static Color CommandPausedPressed => EditorGUIUtility.isProSkin ? new Color32(106, 90, 32, 255) : new Color32(232, 202, 98, 255);
        const float CommandRadius = 3;

        static GUIStyle _commandContent;
        static bool _commandContentPro;

        /// <summary>The icon or glyph of a command button, centered, with no background of its own.</summary>
        static GUIStyle CommandContent
        {
            get
            {
                if (_commandContent == null || _commandContentPro != EditorGUIUtility.isProSkin)
                {
                    _commandContentPro = EditorGUIUtility.isProSkin;
                    _commandContent = new(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, padding = new(0, 0, 0, 0), fontSize = 13 };
                    _commandContent.normal.textColor = _commandContent.hover.textColor = _commandContent.active.textColor = EditorGUIUtility.isProSkin ? new Color32(196, 196, 196, 255) : new Color32(60, 60, 60, 255);
                }
                return _commandContent;
            }
        }

        static readonly Dictionary<string, GUIContent> Icons = new();

        /// <summary>A built-in editor icon ("PlayButton"; "PlayButton On" for the pressed look), with the tooltip.</summary>
        static GUIContent Icon(string name, string tooltip)
        {
            if (!Icons.TryGetValue(name, out GUIContent icon))
            {
                Texture image = EditorGUIUtility.IconContent(name).image;
                Icons[name] = icon = new(image);
            }
            return new(icon.image, tooltip);
        }

        /// <summary>
        /// One button of the group, with a built-in editor icon; <paramref name="on"/> draws it pressed, in
        /// blue (running) or, with <paramref name="paused"/>, yellow. Returns true when clicked.
        /// </summary>
        static bool Command(Rect r, CommandStyle side, string icon, string tooltip, bool enabled, bool on, bool paused = false) =>
            // Only the color shows "on": Unity's "PlayButton On" icon is a stop square, so the plain icon is kept.
            Command(r, side, Icon(icon, tooltip), enabled, on, paused);

        // The button under a mouse press (drawn darker until the mouse is released).
        static Rect _pressedCommand;
        static bool _commandPressed;

        /// <param name="toggled">A setting that is on: drawn pressed.</param>
        static bool Command(Rect r, CommandStyle side, GUIContent content, bool enabled, bool on, bool paused = false, bool toggled = false)
        {
            Event e = Event.current;
            if (e.rawType == EventType.MouseUp) _commandPressed = false;
            else if (e.type == EventType.MouseDown && e.button == 0 && enabled && r.Contains(e.mousePosition))
            {
                _pressedCommand = r;
                _commandPressed = true;
            }
            if (e.type == EventType.Repaint)
            {
                bool hover = enabled && r.Contains(e.mousePosition);
                bool pressed = hover && _commandPressed && _pressedCommand == r;
                // A 1 px gap between joined buttons, and round outer corners, like the toolbar's group.
                Rect body = side == CommandStyle.Left || side == CommandStyle.Mid ? new(r.x, r.y, r.width - 1, r.height) : r;
                float left = side == CommandStyle.Left || side == CommandStyle.Single ? CommandRadius : 0;
                float right = side == CommandStyle.Right || side == CommandStyle.Single ? CommandRadius : 0;
                Color color = on && paused
                    ? (pressed ? CommandPausedPressed : hover ? CommandPausedHover : CommandPaused)
                    : on
                    ? (pressed ? CommandOnPressed : hover ? CommandOnHover : CommandOn)
                    : !enabled ? CommandDisabled : pressed || toggled ? CommandPressed : hover ? CommandHover : CommandNormal;
                GUI.DrawTexture(body, Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0, color, Vector4.zero, new Vector4(left, right, right, left));
            }
            using (new EditorGUI.DisabledScope(!enabled))
                return GUI.Button(r, content, CommandContent) && enabled;
        }

        void Act(SerializedProperty property, Model m, Action<Execution> action)
        {
            property.serializedObject.ApplyModifiedProperties();
            CompiledScript script = m.Field.Script.GetCompiled();
            if (script == null) return;
            Execution run = m.Field.Script.GetExecution(script);
            action(run);
            GUI.changed = true;
        }

        // ---- The box: the code -----------------------------------------------------------------

        void DrawBox(Rect box, SerializedProperty property, Model m)
        {
            float valueWidth = ValueWidth(box.width, LeftWidth(m.CodeLineCount));
            // The dark code background ends just before the value column: the values sit outside it.
            bool scrolling = RowsOf(StateOf(property), m).Total > VisibleLines(m);
            float codeWidth = box.width - (scrolling ? 14 : 0) - MarkWidth - valueWidth - CodeGap;
            float y = box.y + Pad;
            float codeHeight = VisibleLines(m) * CodeLine;
            // It takes the whole box height (the corner grip sits in its bottom-right corner).
            EditorGUI.DrawRect(new(box.x, box.y, Mathf.Max(0, codeWidth), box.height), CodeStyles.BoxBackground);
            // The value column has the same background, from just after the code to the box's scrollbar.
            float valueX = Mathf.Max(0, codeWidth) + 2;
            EditorGUI.DrawRect(new(box.x + valueX, box.y, Mathf.Max(0, box.width - (scrolling ? 14 : 0) - valueX), box.height), CodeStyles.ValueBackground);
            // One resize handle, in the code box's bottom-right corner: sideways the value column's width,
            // up and down the number of lines shown. Handled before the code, so the text area under it
            // never takes the click.
            DrawCornerGrip(new(box.x + codeWidth - CornerGripSize - 2, box.yMax - CornerGripSize - 2, CornerGripSize + 2, CornerGripSize + 2),
                box.width, LeftWidth(m.CodeLineCount), valueWidth, property, m);
            DrawCode(new(box.x, y, box.width, codeHeight), valueWidth, property, m);
            y += codeHeight;
            State state = StateOf(property);
            if (state.HScrollShown)
            {
                // Under the code column only, from the code's left edge, leaving room for the corner grip.
                float left = LeftWidth(m.CodeLineCount);
                var bar = new Rect(box.x + left, y + 2, Mathf.Max(0, codeWidth - left - CornerGripSize - 2), HScrollHeight - 2);
                state.HScroll = GUI.HorizontalScrollbar(bar, state.HScroll, state.HScrollView, 0, state.HScrollContent);
                y += HScrollHeight;
            }
        }

        /// <summary>Touching the code pauses the run (spec 5.3); it follows the edit once the code compiles.</summary>
        void ApplyAndStop(SerializedProperty property, Model m)
        {
            property.serializedObject.ApplyModifiedProperties();
            if (m.Active) m.Run.Pause();
            m.Broken?.Pause();
        }

        // ---- Value column width ------------------------------------------------------------------
        // Dragged on the splitter between the code and the value column; one width for every field,
        // kept in EditorPrefs. Until it is dragged, the column takes about a third of the box.

        const string ValueWidthPref = "TinyLang.ValueColumnWidth";
        const float MinValueWidth = 40;
        static float _valueWidth = float.NaN;

        static float SavedValueWidth
        {
            get
            {
                if (float.IsNaN(_valueWidth)) _valueWidth = EditorPrefs.GetFloat(ValueWidthPref, -1);
                return _valueWidth;
            }
        }

        static float MaxValueWidth(float width, float leftWidth) => Mathf.Max(MinValueWidth, width - leftWidth - 80);

        static float ValueWidth(float boxWidth, float leftWidth)
        {
            float saved = SavedValueWidth;
            return saved > 0 ? Mathf.Clamp(saved, MinValueWidth, MaxValueWidth(boxWidth, leftWidth)) : Mathf.Clamp(boxWidth * 0.36f, 80, 260);
        }

        /// <summary>The gap between the code box and the value column.</summary>
        const float CodeGap = 6;
        const float CornerGripSize = 10;
        static readonly int CornerGripHint = "TinyCornerGrip".GetHashCode();

        /// <summary>
        /// The code box's resize handle: dragging it sideways changes the value column's width (kept in
        /// EditorPrefs, one width for every field), up and down the number of lines shown (snapping to whole lines).
        /// </summary>
        void DrawCornerGrip(Rect r, float boxWidth, float leftWidth, float valueWidth, SerializedProperty property, Model m)
        {
            State state = StateOf(property);
            // The drag is kept in the field's state, not just in hotControl: the control id would follow the
            // number of controls drawn before it, which changes from event to event.
            int id = GUIUtility.GetControlID(CornerGripHint, FocusType.Passive);
            if (state.GripDragging && GUIUtility.hotControl != id) GUIUtility.hotControl = id;
            EditorGUIUtility.AddCursorRect(state.GripDragging ? new(-10000, -10000, 20000, 20000) : r, MouseCursor.ResizeUpLeft);
            Event e = Event.current;
            switch (e.rawType)
            {
                case EventType.Repaint:
                {
                    // Three diagonal strokes of dots, like a window's resize corner.
                    Color c = state.GripDragging || r.Contains(e.mousePosition) ? (EditorGUIUtility.isProSkin ? Color.white : Color.black) : CodeStyles.Muted;
                    for (int i = 0; i < 3; i++)
                        for (int j = 0; j <= i; j++)
                            EditorGUI.DrawRect(new(r.xMax - 3 - 3 * (i - j), r.yMax - 3 - 3 * j, 2, 2), c);
                    break;
                }
                case EventType.MouseDown when e.button == 0 && r.Contains(e.mousePosition):
                    GUIUtility.hotControl = id;
                    GUIUtility.keyboardControl = 0;
                    state.GripDragging = true;
                    state.DragStart = e.mousePosition;
                    state.DragStartLines = VisibleLines(m);
                    state.DragStartValueWidth = valueWidth;
                    e.Use();
                    break;
                case EventType.MouseDrag when state.GripDragging:
                {
                    Vector2 d = e.mousePosition - state.DragStart;
                    _valueWidth = Mathf.Clamp(state.DragStartValueWidth - d.x, MinValueWidth, MaxValueWidth(boxWidth, leftWidth));
                    int lines = Mathf.Clamp(state.DragStartLines + Mathf.RoundToInt(d.y / CodeLine), MinLines, MaxLines);
                    SerializedProperty p = property.FindPropertyRelative("visibleLines");
                    if (p.intValue != lines)
                    {
                        p.intValue = lines;
                        property.serializedObject.ApplyModifiedProperties();
                    }
                    GUI.changed = true;
                    e.Use();
                    break;
                }
                case EventType.MouseUp when state.GripDragging:
                    state.GripDragging = false;
                    GUIUtility.hotControl = 0;
                    if (_valueWidth > 0) EditorPrefs.SetFloat(ValueWidthPref, _valueWidth);
                    e.Use();
                    break;
            }
        }

        void DrawCode(Rect area, float valueWidth, SerializedProperty property, Model m)
        {
            State state = StateOf(property);
            // Ctrl (Cmd) + mouse wheel over the code box changes the font size (the Preferences > TinyLang setting).
            Event wheel = Event.current;
            if (wheel.type == EventType.ScrollWheel && (wheel.control || wheel.command) && area.Contains(wheel.mousePosition))
            {
                int size = CodeStyles.FontSize + (wheel.delta.y < 0 ? 1 : -1);
                if (size >= CodeStyles.MinFontSize && size <= CodeStyles.MaxFontSize)
                {
                    CodeStyles.FontSize = size;
                    UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
                }
                wheel.Use();
            }
            // Shift + wheel (or a sideways wheel / touchpad) scrolls the code sideways.
            else if (wheel.type == EventType.ScrollWheel && state.HScrollShown && area.Contains(wheel.mousePosition) &&
                     (wheel.shift || Mathf.Abs(wheel.delta.x) > Mathf.Abs(wheel.delta.y)))
            {
                float d = wheel.shift && wheel.delta.x == 0 ? wheel.delta.y : wheel.delta.x;
                state.HScroll = Mathf.Clamp(state.HScroll + d * 12, 0, Mathf.Max(0, state.HScrollContent - state.HScrollView));
                wheel.Use();
            }

            float lineH = CodeLine;
            int visible = VisibleLines(m);
            bool wrap = CodeStyles.WordWrap;
            GUIStyle textStyle = CodeStyles.CodeText(wrap), inputStyle = CodeStyles.CodeEdit(wrap);
            RowMap rows = RowsOf(state, m);
            bool scrolling = rows.Total > visible;
            float contentHeight = Mathf.Max(rows.Total, visible) * lineH;
            // The marker strip sits between the content and the scrollbar.
            float innerWidth = area.width - (scrolling ? 14 : 0) - MarkWidth;
            float maxScroll = Mathf.Max(0, contentHeight - area.height);

            // The code scrolls by whole rows: the wheel moves a row per notch step (at least one), and the
            // scrollbar's value is snapped, so no half row shows at the top or bottom.
            if (wheel.type == EventType.ScrollWheel && wheel.delta.y != 0 && maxScroll > 0 && area.Contains(wheel.mousePosition))
            {
                int step = Mathf.RoundToInt(wheel.delta.y);
                if (step == 0) step = wheel.delta.y > 0 ? 1 : -1;
                state.Scroll.y = Mathf.Clamp(state.Scroll.y + step * lineH, 0, maxScroll);
                wheel.Use();
            }
            state.Scroll = GUI.BeginScrollView(area, state.Scroll, new(0, 0, innerWidth, contentHeight));
            state.Scroll.y = Mathf.Min(Mathf.Round(state.Scroll.y / lineH) * lineH, maxScroll);
            try
            {
                float numberWidth = NumberWidth(m.CodeLineCount);
                float leftWidth = BreakWidth + PointerWidth + numberWidth;
                var textRect = new Rect(leftWidth, 0, Mathf.Max(40, innerWidth - leftWidth - valueWidth - CodeGap), contentHeight);

                // Lines longer than the code column: a horizontal scrollbar under the box (see DrawBox), or with
                // word wrap, more rows for them.
                float textWidth = wrap ? 0 : LongestLineWidth(m.Display) + 8;
                // Decided only when the Inspector repaints: in the Layout event the rect is a placeholder (often
                // 1 px wide), and Unity also runs OnGUI outside the view to find tooltips, with another width.
                // Deciding in those passes made the box jump a line every frame. Once shown, the bar stays until
                // the code is clearly narrower, so a width at the edge doesn't flip it either.
                if (Event.current.type == EventType.Repaint && InEditorView)
                {
                    if (wrap && (state.Rows == null || state.RowsText != m.Display || state.RowsWidth != textRect.width || state.RowsFont != CodeStyles.FontSize))
                    {
                        RowMap measured = MeasureRows(m.Display, m.CodeLineCount, textRect.width, inputStyle);
                        bool moved = state.Rows == null || !state.Rows.Start.SequenceEqual(measured.Start);
                        state.Rows = measured;
                        state.RowsText = m.Display;
                        state.RowsWidth = textRect.width;
                        state.RowsFont = CodeStyles.FontSize;
                        if (moved) RepaintView();
                    }
                    bool wide = state.HScrollShown ? textWidth > textRect.width - 16 : textWidth > textRect.width;
                    if (wide != state.HScrollShown)
                    {
                        state.HScrollShown = wide; // the box's height changes with it
                        RepaintView();
                    }
                    state.HScrollView = textRect.width;
                    state.HScrollContent = Mathf.Max(textWidth, textRect.width);
                    state.HScroll = wide ? Mathf.Clamp(state.HScroll, 0, state.HScrollContent - state.HScrollView) : 0;
                }
                // The code inside its clip group: shifted left by the horizontal scroll.
                var codeRect = new Rect(-state.HScroll, 0, state.HScrollContent, contentHeight);
                HashSet<int> pointerLines = PointerLines(m, out HashSet<int> forkLines);

                // The lines in view, 0-based: first up to (not with) last.
                int firstRow = Mathf.Max(0, Mathf.FloorToInt(state.Scroll.y / lineH));
                int first = rows.LineAtRow(firstRow) - 1;
                int last = Mathf.Min(m.CodeLineCount, rows.LineAtRow(firstRow + visible) + 1);
                // The numbers are one label in the code's own font and layout, so they line up with the code
                // on every line, whatever the font's metrics. A wrapped line's extra rows have no number.
                if (Event.current.type == EventType.Repaint)
                    CodeStyles.Gutter.Draw(new(BreakWidth + PointerWidth, 0, numberWidth, contentHeight), new GUIContent(LineNumbers(rows)), false, false, false, false);
                // While paused, or with no run, the main pointer can be dragged (or clicked) to another
                // statement (spec 5.3); with no run this sets a pointer, and Play goes on from it.
                bool movable = m.Script != null && (m.Paused || !m.Active) && m.Broken == null;
                var gutterRect = new Rect(BreakWidth, 0, PointerWidth + numberWidth, contentHeight);
                // Like the breakpoints: the mouse over a line the pointer can go to shows a dimmed ▶,
                // over a pointer a white one.
                int pointerHover = 0;
                if (movable)
                {
                    int over = TrackHoverLine(gutterRect, new(gutterRect.x, state.Scroll.y, gutterRect.width, area.height),
                        state, rows, ref state.PointerHover);
                    if (over > 0 && Event.current.type == EventType.Repaint && !pointerLines.Contains(over) &&
                        (m.Run != null ? m.Run.StatementAtLine(over) : Execution.MainStatementAtLine(m.Script, over)) == null)
                        over = 0; // no statement the pointer can go to
                    pointerHover = over;
                }
                else state.PointerHover = 0;

                if (Event.current.type == EventType.Repaint)
                {
                    GUIStyle p = GutterMark();
                    for (int i = first; i < last; i++)
                    {
                        var g = new Rect(BreakWidth, rows.Top(i + 1) + RowNudge, PointerWidth, lineH);
                        // One ▶ per level (the main flow, and inside each running fork block); a hollow ▷
                        // marks a line whose forked task is still running.
                        int line = i + 1;
                        bool pointer = pointerLines.Contains(line);
                        bool hovered = line == pointerHover;
                        if (!pointer && !hovered && !forkLines.Contains(line)) continue;
                        // Yellow while paused (or with no run: a pointer can only be moved then), blue while running.
                        Color tint = CodeStyles.StateTint(!m.Running);
                        p.normal.textColor = pointer ? (hovered ? Color.white : tint)
                            : hovered ? Dimmed(tint) : tint;
                        p.Draw(g, new GUIContent(pointer || hovered ? "▶" : "▷"), false, false, false, false);
                    }
                }

                // Only the part of the column inside the box counts for hover: the mouse can be below or
                // above the box and still be over the scrolled-away content.
                DrawBreakpoints(new(0, 0, BreakWidth, contentHeight), new(0, state.Scroll.y, BreakWidth, area.height),
                    property, state, m, rows, first, last);

                // The pointer drag. The id is taken even when it can't move, so the code area's id (and
                // focus) doesn't shift.
                int dragId = GUIUtility.GetControlID(FocusType.Passive);
                if (movable)
                {
                    EditorGUIUtility.AddCursorRect(gutterRect, MouseCursor.MoveArrow);
                    Event ev = Event.current;
                    switch (ev.GetTypeForControl(dragId))
                    {
                        case EventType.MouseDown when ev.button == 0 && gutterRect.Contains(ev.mousePosition):
                            GUIUtility.hotControl = dragId;
                            MovePointerTo(m, rows, ev.mousePosition.y);
                            ev.Use();
                            break;
                        case EventType.MouseDrag when GUIUtility.hotControl == dragId:
                            MovePointerTo(m, rows, ev.mousePosition.y);
                            ev.Use();
                            break;
                        case EventType.MouseUp when GUIUtility.hotControl == dragId:
                            GUIUtility.hotControl = 0;
                            ev.Use();
                            break;
                    }
                }

                // The code is clipped where the value column starts: a long line never runs into the fields.
                // Inside, the code is drawn at codeRect: shifted left by the horizontal scroll.
                GUI.BeginGroup(new(textRect.x, 0, textRect.width, contentHeight));
                try
                {
                    // Highlighted text behind, the real (invisible-text) TextArea on top.
                    LanguageSchema schema = null;
                    try { schema = m.Field.Script.Language.Schema; }
                    catch (Exception) { }
                    var codeView = new Rect(0, state.Scroll.y, textRect.width, area.height);
                    TrackHoverName(codeRect, codeView, state, m, inputStyle);
                    if (Event.current.type == EventType.Repaint)
                    {
                        DrawFindMatches(codeRect, codeView, state, m, rows, inputStyle);
                        DrawOccurrences(codeRect, codeView, state, m, rows, inputStyle);
                    }
                    if (Event.current.type == EventType.Repaint)
                        textStyle.Draw(codeRect, new GUIContent(ToDisplay(CodeStyles.Highlight(m.Code, schema))), false, false, false, false);

                    // The TextArea edits the display text, where a tab is a pair of no-break spaces (so it is
                    // drawn two characters wide); FromDisplay turns each pair back into a real tab.
                    string controlName = "TinyCode_" + FieldKey(property);
                    string code = m.Display;
                    bool changed = false;
                    Event e = Event.current;
                    bool focusedHere = GUI.GetNameOfFocusedControl() == controlName;
                    if (e.type == EventType.KeyDown && focusedHere &&
                        (e.keyCode == KeyCode.Tab || e.character == '\t' || e.keyCode == KeyCode.Backspace || e.keyCode == KeyCode.Delete))
                    {
                        bool handled = e.keyCode == KeyCode.Tab || e.character == '\t';
                        if (GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl) is TextEditor te)
                        {
                            int caret = te.cursorIndex;
                            string t = te.text;
                            if (e.keyCode == KeyCode.Tab)
                            {
                                te.ReplaceSelection(DisplayTab);
                                changed = true;
                            }
                            else if (!te.hasSelection && e.keyCode == KeyCode.Backspace && caret >= 2 && IsDisplayTabAt(t, caret - 2))
                            {
                                // Backspace and Delete remove a whole tab, never half of one.
                                te.selectIndex = caret - 2;
                                te.DeleteSelection();
                                changed = handled = true;
                            }
                            else if (!te.hasSelection && e.keyCode == KeyCode.Delete && IsDisplayTabAt(t, caret))
                            {
                                te.selectIndex = caret + 2;
                                te.DeleteSelection();
                                changed = handled = true;
                            }
                            if (changed) code = te.text;
                        }
                        if (handled) e.Use();
                    }

                    // A double-click on indentation is handled here, before the TextArea's own word selection sees it.
                    if (e.type == EventType.MouseDown && e.button == 0 && e.clickCount == 2 && focusedHere &&
                        codeRect.Contains(e.mousePosition) && SelectTabRun(codeRect, code, e.mousePosition, inputStyle))
                        e.Use();

                    // Ctrl+Z / Ctrl+Y (Cmd on macOS) are taken here, so the TextArea can't swallow them. The
                    // undo runs at once (not on the next editor tick, which you can feel), and the GUI pass
                    // ends right after it: the undo can rebuild the Inspector, which disposes the
                    // SerializedObject this pass is drawing with.
                    if (focusedHere && e.type == EventType.KeyDown && UndoKey(e) is bool redo)
                    {
                        e.Use();
                        _undoExit = true;
                        if (redo) Undo.PerformRedo();
                        else Undo.PerformUndo();
                        GUIUtility.ExitGUI();
                    }
                    // Ctrl+S (Cmd+S) too: GUI.TextArea uses up every key without a character, so the Save shortcut
                    // never saw it while the caret was in the code.
                    if (focusedHere && e.type == EventType.KeyDown && e.keyCode == KeyCode.S && !e.shift && !e.alt && ActionKey(e))
                    {
                        e.Use();
                        EditorApplication.delayCall += () => EditorApplication.ExecuteMenuItem("File/Save");
                    }
                    // Ctrl+F / Ctrl+H open the find bar (with replace), filled with the selected text.
                    if (focusedHere && e.type == EventType.KeyDown && (e.keyCode == KeyCode.F || e.keyCode == KeyCode.H) && !e.alt && ActionKey(e))
                    {
                        e.Use();
                        if (e.keyCode == KeyCode.F && state.FindOpen)
                        {
                            // Ctrl+F toggles: it closes an open bar.
                            state.FindOpen = state.ReplaceOpen = false;
                            RepaintView();
                        }
                        else
                        {
                            string selected = FocusedTextEditor() is TextEditor selEditor ? FromDisplay(selEditor.SelectedText) : "";
                            OpenFind(state, e.keyCode == KeyCode.H, selected);
                        }
                    }
                    if (focusedHere) FollowUndo(state, code);

                    GUI.SetNextControlName(controlName);
                    EditorGUI.BeginChangeCheck();
                    string edited = GUI.TextArea(codeRect, code, inputStyle);
                    if (EditorGUI.EndChangeCheck() || changed)
                    {
                        string now = changed ? code : edited;
                        bool joins = BeginCodeEdit(state, m.Display, now);
                        SerializedProperty codeProp = property.FindPropertyRelative("code");
                        codeProp.stringValue = FromDisplay(now);
                        ShiftBreakpoints(property, m.Code, codeProp.stringValue);
                        state.EditedHere = true;
                        ApplyAndStop(property, m);
                        int after = FocusedTextEditor() is TextEditor te ? te.cursorIndex : state.Cursor;
                        EndCodeEdit(state, joins, after);
                    }
                    if (focusedHere) KeepCaretOutOfTabs(state);
                    // The find bar closed on a match: the code gets the focus back with the match selected.
                    if (focusedHere && state.SelectStart >= 0 && e.type == EventType.Repaint && FocusedTextEditor() is TextEditor pickEditor &&
                        pickEditor.text == code)
                    {
                        pickEditor.selectIndex = Mathf.Min(state.SelectStart, code.Length);
                        pickEditor.cursorIndex = Mathf.Min(state.SelectEnd, code.Length);
                        state.SelectStart = -1;
                        RepaintView();
                    }
                    TrackCaret(state, controlName);
                    // The current match scrolled into view (to the middle) when it changed.
                    if (state.FindReveal && e.type == EventType.Repaint)
                    {
                        state.FindReveal = false;
                        List<Occurrence> found = FindMatches(state, m);
                        if (found.Count > 0)
                        {
                            var content = new GUIContent(code);
                            float y0 = inputStyle.GetCursorPixelPosition(codeRect, content, 0).y;
                            float my = Mathf.Round((inputStyle.GetCursorPixelPosition(codeRect, content, found[state.FindCurrent].Start).y - y0) / lineH) * lineH;
                            if (my < state.Scroll.y || my + lineH > state.Scroll.y + area.height)
                            {
                                state.Scroll.y = Mathf.Clamp(Mathf.Round((my - area.height / 2) / lineH) * lineH, 0, Mathf.Max(0, contentHeight - area.height));
                                RepaintView();
                            }
                        }
                    }

                    // Keep the caret in view sideways when it moves (typing at the end of a long line).
                    if (focusedHere && state.HScrollShown && e.type == EventType.Repaint && FocusedTextEditor() is TextEditor caretEditor &&
                        caretEditor.cursorIndex != state.HScrollCaret)
                    {
                        state.HScrollCaret = caretEditor.cursorIndex;
                        float cx = CodeStyles.CodeInput.GetCursorPixelPosition(codeRect, new(code), caretEditor.cursorIndex).x;
                        float target = state.HScroll;
                        if (cx < 4) target += cx - 24;
                        else if (cx > textRect.width - 8) target += cx - textRect.width + 24;
                        target = Mathf.Clamp(target, 0, state.HScrollContent - state.HScrollView);
                        if (!Mathf.Approximately(target, state.HScroll))
                        {
                            state.HScroll = target;
                            RepaintView();
                        }
                    }

                    // Keep the caret in view vertically when it moves or the text changes (a new line, arrows past
                    // the edge). Only then: the wheel can still scroll the caret away.
                    if (focusedHere && e.type == EventType.Repaint && FocusedTextEditor() is TextEditor rowEditor &&
                        (rowEditor.cursorIndex != state.VScrollCaret || code != state.VScrollText))
                    {
                        state.VScrollCaret = rowEditor.cursorIndex;
                        state.VScrollText = code;
                        // The caret's row, from its offset to the first caret position (as in MeasureRows): the
                        // position alone is a row low.
                        var content = new GUIContent(code);
                        float y0 = inputStyle.GetCursorPixelPosition(codeRect, content, 0).y;
                        float cy = Mathf.Round((inputStyle.GetCursorPixelPosition(codeRect, content, rowEditor.cursorIndex).y - y0) / lineH) * lineH;
                        float target = state.Scroll.y;
                        if (cy < target) target = cy;
                        else if (cy + lineH > target + area.height) target = cy + lineH - area.height;
                        target = Mathf.Clamp(target, 0, Mathf.Max(0, contentHeight - area.height));
                        if (!Mathf.Approximately(target, state.Scroll.y))
                        {
                            state.Scroll.y = target;
                            RepaintView();
                        }
                    }

                    if (e.type == EventType.Repaint) DrawCodeSquiggles(codeRect, m, inputStyle);
                }
                finally
                {
                    GUI.EndGroup();
                }

                // Value column, one cell per declaration line
                float cellX = innerWidth - valueWidth - 4;
                // The fields reach the box's right edge.
                float cellWidth = innerWidth - cellX;
                // A field is one pixel taller than its line, so neighbours overlap by a pixel instead of leaving uneven gaps.
                foreach (KeyValuePair<int, VariableDeclaration> kv in m.DeclarationsByLine)
                {
                    int line = kv.Key;
                    if (line < 1 || line - 1 < first - 1 || line - 1 > last) continue;
                    Rect cell = CellRect(cellX, cellWidth, rows.Top(line), lineH);
                    VariableDeclaration d = kv.Value;
                    if (d.Symbol == null) continue;
                    if (d.IsRef) DrawRefCell(cell, property, m, d.Symbol);
                    else DrawValueCell(cell, m, d.Symbol, d.Initializer, d.Symbol.Type);
                }
                // The [In] / [Out] rows: their values.
                foreach (KeyValuePair<int, HeaderRow> kv in m.RowsByLine)
                {
                    int line = kv.Key;
                    if (line < 1 || line - 1 < first - 1 || line - 1 > last || m.DeclarationsByLine.ContainsKey(line)) continue;
                    Rect cell = CellRect(cellX, cellWidth, rows.Top(line), lineH);
                    HeaderRow row = kv.Value;
                    DrawValueCell(cell, m, row.Symbol, row.Default ?? row.Computed, row.Symbol.Type);
                }

                // Every flow's current wait (the main code's and each running task's) shows its progress on its own line.
                if (m.Active)
                {
                    var waits = new List<ActiveWait> { m.Run.CurrentWait };
                    foreach (ForkTask t in m.Run.Tasks)
                        if (t.IsRunning) waits.Add(t.flow.Wait);
                    foreach (ActiveWait wait in waits)
                    {
                        if (wait?.Statement == null) continue;
                        int line = wait.Statement.Span.Line;
                        if (line >= 1 && !m.DeclarationsByLine.ContainsKey(line))
                            DrawWaitCell(CellRect(cellX, cellWidth, rows.Top(line), lineH), m, wait);
                    }
                }
            }
            finally
            {
                GUI.EndScrollView();
            }
            DrawMarks(new(area.x + innerWidth, area.y, MarkWidth, area.height), contentHeight, state, m, rows);
        }

        // ---- Marker strip ---------------------------------------------------------------------------
        // Right of the code, by the scrollbar: the whole script in the box's height, with a tick where the
        // pointers, breakpoints, errors, warnings, find matches and the hovered name's occurrences are.
        // A click scrolls there.

        const float MarkWidth = 6;

        static Color SearchMarkColor => new(0.35f, 0.85f, 0.35f);
        static Color HoverMarkColor => EditorGUIUtility.isProSkin ? new(0.75f, 0.75f, 0.75f) : new(0.4f, 0.4f, 0.4f);

        static void DrawMarks(Rect strip, float contentHeight, State state, Model m, RowMap rows)
        {
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && strip.Contains(e.mousePosition))
            {
                float y = (e.mousePosition.y - strip.y) / strip.height * contentHeight;
                state.Scroll.y = Mathf.Clamp(Mathf.Round((y - strip.height / 2) / CodeLine) * CodeLine, 0, Mathf.Max(0, contentHeight - strip.height));
                e.Use();
                RepaintView();
                return;
            }
            if (e.type != EventType.Repaint) return;

            EditorGUI.DrawRect(strip, EditorGUIUtility.isProSkin ? new(0, 0, 0, 0.2f) : new(0, 0, 0, 0.08f));
            float h = Mathf.Max(2, Mathf.Round(CodeLine / contentHeight * strip.height));
            void Mark(int line, Color color)
            {
                if (line < 1 || line > m.CodeLineCount) return;
                float y = Mathf.Min(strip.y + Mathf.Floor(rows.Top(line) / contentHeight * strip.height), strip.yMax - h);
                EditorGUI.DrawRect(new(strip.x, y, strip.width, h), color);
            }

            // The least important first: later marks paint over earlier ones on the same pixels.
            if (state.HoverName != null)
                foreach (Occurrence o in IdentifiersOf(state, m))
                    if (o.Name == state.HoverName) Mark(o.Line, HoverMarkColor);
            foreach (Occurrence o in FindMatches(state, m)) Mark(o.Line, SearchMarkColor);
            if (m.Result != null)
                foreach (Diagnostic d in m.Result.Diagnostics)
                    if (!d.IsError) Mark(d.Line, CodeStyles.WarningColor);
            foreach (int line in m.Field.Breakpoints) Mark(line, BreakColor);
            if (m.Active)
            {
                // The main pointer in the state's color (yellow paused, blue running), the forks' paler.
                Color tint = CodeStyles.StateTint(!m.Running);
                Color fork = Color.Lerp(tint, Color.white, 0.5f);
                foreach (ForkTask t in m.Run.Tasks)
                    if (t.IsRunning && t.Fork.Body != null && t.flow.CurrentStatement != null) Mark(t.flow.CurrentStatement.Span.Line, fork);
                if (m.Run.CurrentStatement != null) Mark(m.Run.CurrentStatement.Span.Line, tint);
            }
            if (m.Result != null)
                foreach (Diagnostic d in m.Result.Diagnostics)
                    if (d.IsError) Mark(d.Line, CodeStyles.ErrorColor);
            if (m.Run != null && m.Run.Status == ExecutionStatus.Failed && m.Run.Error != null) Mark(m.Run.Error.Line, CodeStyles.ErrorColor);
        }

        // ---- Breakpoints --------------------------------------------------------------------------
        // A click in the column left of the line numbers toggles a line's breakpoint (a red dot). They
        // are saved with the field; only a run started in debug mode stops at them.

        static readonly Color BreakColor = new(0.85f, 0.2f, 0.2f);

        /// <summary>
        /// A set breakpoint is a red ●; the mouse over an empty line shows a dimmed one (a click sets it),
        /// over a set one a white one (a click clears it). The control id is always taken, so the code
        /// area's id never shifts.
        /// </summary>
        void DrawBreakpoints(Rect column, Rect visible, SerializedProperty property, State state, Model m, RowMap rows, int first, int last)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive);
            float lineH = CodeLine;
            Event e = Event.current;
            IReadOnlyList<int> lines = m.Field.Breakpoints;
            int hover = TrackHoverLine(column, visible, state, rows, ref state.BreakHover);

            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown when e.button == 0 && hover > 0:
                    ToggleBreakpoint(property, hover);
                    e.Use();
                    break;
                case EventType.Repaint:
                {
                    // A ● (U+25CF) in the code font, like the ▶ pointers, so it scales with the font size.
                    // (⬤ U+2B24 is not in JetBrains Mono: it would come from a fallback font.)
                    GUIStyle style = GutterMark();
                    var content = new GUIContent("●");
                    // A method's Run ignores them: they show dimmed except while a debug run goes.
                    bool live = m.Field.Script.Kind == ScriptKind.Coroutine || (m.Active && m.Run.IsDebug);
                    for (int i = first; i < last; i++)
                    {
                        int line = i + 1;
                        bool on = lines != null && lines.Contains(line);
                        bool hovered = line == hover;
                        if (!on && !hovered) continue;
                        style.normal.textColor = on ? (hovered ? Color.white : live ? BreakColor : Dimmed(BreakColor)) : Dimmed(BreakColor);
                        style.Draw(new(column.x, rows.Top(line) + RowNudge, column.width, lineH), content, false, false, false, false);
                    }
                    break;
                }
            }
            EditorGUIUtility.AddCursorRect(column, MouseCursor.Link);
        }

        static Color Dimmed(Color c) => new(c.r, c.g, c.b, 0.35f);

        /// <summary>
        /// A gutter mark (●, ▶) in the code font, centred. It is drawn with its normal state only:
        /// GUI.Label would switch to the hover state (another text colour) whenever the mouse is over it.
        /// </summary>
        static GUIStyle GutterMark() => new(CodeStyles.Gutter) { alignment = TextAnchor.MiddleCenter, padding = new(0, 0, 0, 0) };

        /// <summary>
        /// The line (1-based) under the mouse in <paramref name="column"/>, 0 when none. Only the part
        /// inside <paramref name="visible"/> counts (the mouse can be outside the box and still be over the
        /// scrolled-away content). On every mouse event the view repaints when the line changed from
        /// <paramref name="last"/>, also when the mouse leaves the column or the window.
        /// </summary>
        static int TrackHoverLine(Rect column, Rect visible, State state, RowMap rows, ref int last)
        {
            Event e = Event.current;
            // Hover needs mouse-move events; the Inspector doesn't always get them.
            EditorWindow over = EditorWindow.mouseOverWindow;
            if (over != null && visible.Contains(e.mousePosition))
            {
                over.wantsMouseMove = true;
                over.wantsMouseEnterLeaveWindow = true;
            }

            // After the mouse leaves the window, a repaint still sees its last position there.
            if (e.type == EventType.MouseLeaveWindow) state.MouseOut = true;
            else if (e.type == EventType.MouseMove || e.type == EventType.MouseEnterWindow || e.type == EventType.MouseDown) state.MouseOut = false;

            int hover = 0;
            if (!state.MouseOut && column.Contains(e.mousePosition) && visible.Contains(e.mousePosition))
                hover = rows.LineAt(e.mousePosition.y);

            switch (e.type)
            {
                case EventType.MouseMove:
                case EventType.MouseDrag:
                case EventType.MouseEnterWindow:
                case EventType.MouseLeaveWindow:
                    if (hover != last)
                    {
                        last = hover;
                        RepaintView();
                    }
                    break;
                case EventType.Repaint:
                    last = hover;
                    break;
            }
            return hover;
        }

        static void ToggleBreakpoint(SerializedProperty property, int line)
        {
            SerializedProperty list = property.FindPropertyRelative("breakpoints");
            if (list == null) return;
            for (int i = 0; i < list.arraySize; i++)
            {
                if (list.GetArrayElementAtIndex(i).intValue != line) continue;
                list.DeleteArrayElementAtIndex(i);
                property.serializedObject.ApplyModifiedProperties();
                GUI.changed = true;
                return;
            }
            list.InsertArrayElementAtIndex(list.arraySize);
            list.GetArrayElementAtIndex(list.arraySize - 1).intValue = line;
            property.serializedObject.ApplyModifiedProperties();
            GUI.changed = true;
        }

        /// <summary>
        /// Keeps the breakpoints on their lines when a code edit adds or removes lines: those below the
        /// edit move with it, those on removed lines go. Part of the same Undo step as the edit.
        /// </summary>
        static void ShiftBreakpoints(SerializedProperty property, string before, string after)
        {
            SerializedProperty list = property.FindPropertyRelative("breakpoints");
            if (list == null || list.arraySize == 0) return;
            Diff(before, after, out int start, out int removed, out int inserted);
            int removedBreaks = Count(before, start, removed), insertedBreaks = Count(after, start, inserted);
            if (removedBreaks == 0 && insertedBreaks == 0) return;
            int editLine = Count(before, 0, start) + 1;
            // An edit at the very start of a line that removes no line break pushes that line down too.
            bool lineStart = start == 0 || before[start - 1] == '\n';
            int lastKept = lineStart && removedBreaks == 0 ? editLine - 1 : editLine;
            int delta = insertedBreaks - removedBreaks;
            for (int i = list.arraySize - 1; i >= 0; i--)
            {
                SerializedProperty item = list.GetArrayElementAtIndex(i);
                int line = item.intValue;
                if (line <= lastKept) continue;
                if (line <= editLine + removedBreaks && removedBreaks > 0) list.DeleteArrayElementAtIndex(i);
                else item.intValue = line + delta;
            }
        }

        static int Count(string text, int start, int length)
        {
            int n = 0;
            for (int i = start; i < start + length; i++)
                if (text[i] == '\n') n++;
            return n;
        }

        // ---- Undo ---------------------------------------------------------------------------------
        // Every code edit is a Unity Undo step on the serialized code, so Ctrl+Z / Ctrl+Y (and Edit >
        // Undo) work while typing and the Inspector, scene and prefab stay in step. Keystrokes are
        // grouped like in a code editor: one step per run of typing or of deleting at one place, which
        // ends after a pause, at a new word, at a line break, when the caret jumps, or at a paste or a
        // replaced selection. After an undo or redo the caret goes to where the text changed.

        internal enum EditKind { None, Insert, Delete }

        const double BurstPause = 1.0;
        static int _undoCount;

        [InitializeOnLoadMethod]
        static void HookUndo()
        {
            Undo.undoRedoPerformed += () => _undoCount++;
            Undo.undoRedoEvent += OnUndoRedo;
        }

        /// <summary>The caret before and after one Undo step of code edits (a burst of typing counts as one).</summary>
        sealed class CaretStep
        {
            public State State;
            public int BeforeCursor, BeforeSelect, AfterCursor;
        }

        /// <summary>The caret of each code-edit Undo step, by Undo group.</summary>
        static readonly Dictionary<int, CaretStep> CaretSteps = new();

        /// <summary>An undo puts the caret (and selection) back where it was before the edit; a redo puts it where the edit left it.</summary>
        static void OnUndoRedo(in UndoRedoInfo info)
        {
            if (!CaretSteps.TryGetValue(info.undoGroup, out CaretStep step)) return;
            step.State.UndoCursor = info.isRedo ? step.AfterCursor : step.BeforeCursor;
            step.State.UndoSelect = info.isRedo ? step.AfterCursor : step.BeforeSelect;
        }

        /// <summary>The changed part of an edit: the common prefix length, and how much each side holds after it.</summary>
        static void Diff(string before, string after, out int start, out int removed, out int inserted)
        {
            start = 0;
            int max = Mathf.Min(before.Length, after.Length);
            while (start < max && before[start] == after[start]) start++;
            int end = 0;
            while (end < max - start && before[before.Length - 1 - end] == after[after.Length - 1 - end]) end++;
            removed = before.Length - start - end;
            inserted = after.Length - start - end;
        }

        /// <summary>
        /// Ctrl+Z → false (undo); Ctrl+Y or Ctrl+Shift+Z → true (redo); anything else → null. Also
        /// matches the character half of the key press, so the TextArea never types a control character.
        /// </summary>
        static bool? UndoKey(Event e)
        {
            bool action = Application.platform == RuntimePlatform.OSXEditor ? e.command : e.control;
            if (!action || e.alt) return null;
            KeyCode k = e.keyCode;
            char c = char.ToLowerInvariant(e.character);
            bool z = k == KeyCode.Z || c == 'z' || c == '\u001a';
            bool y = k == KeyCode.Y || c == 'y' || c == '\u0019';
            if (z) return e.shift;
            if (y) return true;
            return null;
        }

        /// <summary>
        /// Decides, before a code edit is applied, whether it joins the Undo step of the edit before it.
        /// When it doesn't, a new Undo group is started, so the edit is a step of its own.
        /// </summary>
        static bool BeginCodeEdit(State state, string before, string after)
        {
            Diff(before, after, out int start, out int removed, out int inserted);
            EditKind kind = removed == 0 && inserted > 0 ? EditKind.Insert : inserted == 0 && removed > 0 ? EditKind.Delete : EditKind.None;
            string typed = kind == EditKind.Insert ? after.Substring(start, inserted) : "";
            double now = EditorApplication.timeSinceStartup;

            bool joins = state.BurstGroup >= 0 && kind != EditKind.None && kind == state.BurstKind &&
                         now - state.BurstTime < BurstPause && state.SeenUndo == _undoCount;
            if (joins && kind == EditKind.Insert)
            {
                // One character typed right after the last one, and not the start of a new word or line.
                bool newWord = typed.Length > 0 && !char.IsWhiteSpace(typed[0]) && start > 0 && char.IsWhiteSpace(after[start - 1]) && after[start - 1] != Nbsp;
                joins = start == state.BurstEnd && typed.Length == 1 && typed[0] != '\n' && !newWord;
            }
            else if (joins && kind == EditKind.Delete)
            {
                // Backspace keeps the caret at the left of what it removed; Delete keeps it in place.
                joins = start + removed == state.BurstEnd || start == state.BurstEnd;
            }

            if (!joins) Undo.IncrementCurrentGroup();
            // A paste, a replaced selection or a typed line break is a step of its own.
            state.BurstSingle = kind == EditKind.Insert ? typed.Length == 1 && typed[0] != '\n' : kind == EditKind.Delete;
            state.BurstKind = kind;
            state.BurstTime = now;
            state.BurstEnd = start + inserted;
            state.SeenUndo = _undoCount;
            return joins;
        }

        /// <summary>
        /// Names the Undo step of the applied code edit, and folds it into the burst's step when it joins it.
        /// Remembers the step's caret: <see cref="State.Cursor"/> still holds the caret from before the
        /// edit, <paramref name="afterCursor"/> is where the edit left it.
        /// </summary>
        static void EndCodeEdit(State state, bool joins, int afterCursor)
        {
            Undo.SetCurrentGroupName("Edit Code");
            int group = joins ? state.BurstGroup : Undo.GetCurrentGroup();
            if (joins) Undo.CollapseUndoOperations(state.BurstGroup);
            if (joins && CaretSteps.TryGetValue(group, out CaretStep step)) step.AfterCursor = afterCursor;
            else CaretSteps[group] = new()
	            { State = state, BeforeCursor = state.Cursor, BeforeSelect = state.Select, AfterCursor = afterCursor };
            state.BurstGroup = state.BurstSingle ? group : -1;
            Undo.IncrementCurrentGroup();
        }

        /// <summary>
        /// After an undo or redo, the focused code area shows the restored text with the caret where
        /// the text changed, instead of keeping a caret that may now be anywhere. Call before the TextArea.
        /// </summary>
        static void FollowUndo(State state, string code)
        {
            if (state.SeenUndo == _undoCount) return;
            state.SeenUndo = _undoCount;
            state.BurstGroup = -1;
            int cursor = state.UndoCursor, select = state.UndoSelect;
            state.UndoCursor = -1;
            if (!(FocusedTextEditor() is TextEditor te) || te.text == code) return;
            if (cursor < 0)
            {
                // Not one of this box's recorded steps: put the caret at the end of the change.
                Diff(te.text, code, out int start, out _, out int inserted);
                cursor = select = start + inserted;
            }
            te.text = code;
            te.cursorIndex = Mathf.Clamp(cursor, 0, code.Length);
            te.selectIndex = Mathf.Clamp(select, 0, code.Length);
            state.Cursor = te.cursorIndex;
            state.Select = te.selectIndex;
        }

        /// <summary>
        /// Remembers the caret and selection of the focused code area, so the next pass can tell which
        /// way the caret moved (see <see cref="KeepCaretOutOfTabs"/>). Call right after the code TextArea.
        /// </summary>
        static void TrackCaret(State state, string controlName)
        {
            // In a used event every control id is -1, so the focused control can't be matched by name.
            if (Event.current.type == EventType.Used || GUI.GetNameOfFocusedControl() != controlName) return;
            if (!(FocusedTextEditor() is TextEditor te)) return;
            state.Cursor = te.cursorIndex;
            state.Select = te.selectIndex;
        }

        // ---- Tabs ------------------------------------------------------------------------------
        // The text engine draws a real tab about eight characters wide, and IMGUI has no setting for
        // it. So the code box never shows a real tab: it edits a display text where every tab is two
        // no-break spaces (U+00A0, as wide as a space in the monospace code font), and turns each pair
        // back into a tab when it stores the code. Ordinary spaces are never touched, so a line that
        // starts with spaces stays a compile error. A no-break space typed or pasted into the box is
        // read the same way (a pair is a tab, a lone one is dropped).

        const char Nbsp = '\u00A0';
        static readonly string DisplayTab = new(Nbsp, CodeStyles.TabWidth);

        static string ToDisplay(string code) => code.IndexOf('\t') < 0 ? code : code.Replace("\t", DisplayTab);

        /// <summary>Maps an index in the code to the same place in <see cref="ToDisplay"/>'s text.</summary>
        static int ToDisplayIndex(string code, int index)
        {
            int tabs = 0;
            for (int i = 0; i < index && i < code.Length; i++)
                if (code[i] == '\t') tabs++;
            return index + tabs * (CodeStyles.TabWidth - 1);
        }

        static string FromDisplay(string text)
        {
            if (text.IndexOf(Nbsp) < 0) return text;
            var sb = new System.Text.StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                if (text[i] != Nbsp)
                {
                    sb.Append(text[i++]);
                    continue;
                }
                int run = 0;
                while (i + run < text.Length && text[i + run] == Nbsp) run++;
                sb.Append('\t', run / CodeStyles.TabWidth);
                i += run;
            }
            return sb.ToString();
        }

        /// <summary>Does a whole display tab start at <paramref name="index"/> (counted in pairs from the start of its run)?</summary>
        static bool IsDisplayTabAt(string text, int index)
        {
            if (index < 0 || index + CodeStyles.TabWidth > text.Length) return false;
            for (int k = 0; k < CodeStyles.TabWidth; k++)
                if (text[index + k] != Nbsp) return false;
            return TabOffset(text, index) == 0;
        }

        /// <summary>How far <paramref name="index"/> is into a display tab: 0 on a tab boundary.</summary>
        static int TabOffset(string text, int index)
        {
            int runStart = index;
            while (runStart > 0 && text[runStart - 1] == Nbsp) runStart--;
            return (index - runStart) % CodeStyles.TabWidth;
        }

        /// <summary>
        /// A double-click on indentation selects only that line's tabs: the TextEditor's word selection
        /// would also take the line break and the end of the line above. Returns false when the click is
        /// not on a tab (the TextEditor then selects the word as usual).
        /// </summary>
        static bool SelectTabRun(Rect textRect, string text, Vector2 clickAt, GUIStyle style)
        {
            if (!(FocusedTextEditor() is TextEditor te)) return false;
            int index = style.GetCursorStringIndex(textRect, new(text), clickAt);
            // The click may land just before or just after a tab's space.
            if ((index >= text.Length || text[index] != Nbsp) && index > 0 && index - 1 < text.Length && text[index - 1] == Nbsp) index--;
            if (index < 0 || index >= text.Length || text[index] != Nbsp) return false;
            int start = index, end = index;
            while (start > 0 && text[start - 1] == Nbsp) start--;
            while (end < text.Length && text[end] == Nbsp) end++;
            te.selectIndex = start;
            te.cursorIndex = end;
            return true;
        }

        /// <summary>
        /// The TextEditor of the focused text control, or null. QueryStateObject throws (instead of
        /// returning null) when the focused control has no state object, for example during the
        /// tooltip pass of an IMGUIContainer.
        /// </summary>
        static TextEditor FocusedTextEditor()
        {
            int id = GUIUtility.keyboardControl;
            if (id == 0) return null;
            try { return GUIUtility.QueryStateObject(typeof(TextEditor), id) as TextEditor; }
            catch (KeyNotFoundException) { return null; }
        }

        /// <summary>The caret never stops inside a display tab: it moves on in the direction it was going.</summary>
        static void KeepCaretOutOfTabs(State state)
        {
            if (!(FocusedTextEditor() is TextEditor te)) return;
            string t = te.text;
            int Fix(int index, int previous)
            {
                if (index <= 0 || index >= t.Length || t[index] != Nbsp || t[index - 1] != Nbsp) return index;
                int offset = TabOffset(t, index);
                if (offset == 0) return index;
                return index >= previous ? index + (CodeStyles.TabWidth - offset) : index - offset;
            }
            int cursor = Fix(te.cursorIndex, state.Cursor);
            int select = te.hasSelection ? Fix(te.selectIndex, state.Select) : cursor;
            if (cursor != te.cursorIndex || select != te.selectIndex)
            {
                te.cursorIndex = cursor;
                te.selectIndex = select;
            }
        }
        

        static HashSet<int> PointerLines(Model m, out HashSet<int> forkLines)
        {
            var pointers = new HashSet<int>();
            forkLines = new();
            if (!m.Active) return pointers;
            Statement s = m.Run.CurrentStatement;
            if (s != null) pointers.Add(s.Span.Line);
            foreach (ForkTask t in m.Run.Tasks)
            {
                if (!t.IsRunning) continue;
                forkLines.Add(t.ForkStatement.Span.Line);
                if (t.Fork.Body != null && t.flow.CurrentStatement != null)
                    pointers.Add(t.flow.CurrentStatement.Span.Line);
            }
            return pointers;
        }

        static string _widthText;
        static int _widthFontSize;
        static float _width;

        /// <summary>The width of the longest display line in the code font (cached for the last text).</summary>
        static float LongestLineWidth(string display)
        {
            if (display == _widthText && _widthFontSize == CodeStyles.FontSize) return _width;
            // A monospaced font: the line with the most characters is the widest.
            string longest = "";
            int start = 0;
            while (start <= display.Length)
            {
                int end = display.IndexOf('\n', start);
                if (end < 0) end = display.Length;
                if (end - start > longest.Length) longest = display.Substring(start, end - start);
                start = end + 1;
            }
            _widthText = display;
            _widthFontSize = CodeStyles.FontSize;
            return _width = longest.Length == 0 ? 0 : CodeStyles.CodeInput.CalcSize(new(longest)).x;
        }

        static string _numbers = "";
        static RowMap _numbersFor;

        /// <summary>The line numbers, each on its line's first row (cached for the last row map).</summary>
        static string LineNumbers(RowMap rows)
        {
            if (rows == _numbersFor) return _numbers;
            var sb = new System.Text.StringBuilder();
            for (int i = 1; i <= rows.LineCount; i++)
            {
                if (i > 1) sb.Append('\n', rows.Start[i - 1] - rows.Start[i - 2]);
                sb.Append(i.ToString(CultureInfo.InvariantCulture));
            }
            _numbersFor = rows;
            return _numbers = sb.ToString();
        }

        static void MovePointerTo(Model m, RowMap rows, float y)
        {
            int line = rows.LineAt(y);
            Execution run = RunOf(m);
            if (run == null) return;
            // The main pointer, or the pointer of a running fork whose block holds the line. With no run,
            // the main pointer: the run starts there, paused.
            Statement target = run.StatementAtLine(line);
            if (target != null && run.MovePointer(target)) GUI.changed = true;
        }

        /// <summary>The field's run for the current code, made when there is none yet (a value or a pointer set before any run).</summary>
        static Execution RunOf(Model m)
        {
            if (m.Run == null && m.Script != null) m.Run = m.Field.Script.GetExecution(m.Script);
            return m.Run;
        }

        // ---- Find / replace -------------------------------------------------------------------------
        // Ctrl+F in the code opens a bar above the code box: the find text, match case, whole word, the
        // count, previous / next and close. Ctrl+H adds a row with the replace text, Replace and All. Enter
        // goes to the next match (Shift+Enter the previous one), Esc closes the bar and selects the match.

        static string FieldKey(SerializedProperty p) => p.serializedObject.targetObject.GetEntityId() + "_" + p.propertyPath;

        /// <summary>Ctrl on Windows and Linux, Cmd on macOS.</summary>
        static bool ActionKey(Event e) => Application.platform == RuntimePlatform.OSXEditor ? e.command : e.control;

        static float FindHeight(State s) => s.FindOpen ? (s.ReplaceOpen ? 2 : 1) * (Line + Spacing) : 0;

        // Green: amber would read as a warning in the marker strip.
        static Color MatchColor => new(0.35f, 0.85f, 0.35f, 0.22f);
        static Color CurrentMatchColor => new(0.35f, 0.85f, 0.35f, 0.5f);

        static void OpenFind(State s, bool replace, string selected)
        {
            s.FindOpen = true;
            s.ReplaceOpen = replace;
            if (!string.IsNullOrEmpty(selected) && selected.IndexOf('\n') < 0) s.FindText = selected;
            s.FocusFind = s.FindFromCaret = true;
            RepaintView();
        }

        static bool WordChar(string text, int i) => i >= 0 && i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_');

        /// <summary>The find text's matches in the code, with their spans in the display text; none while the bar is closed.</summary>
        static List<Occurrence> FindMatches(State s, Model m)
        {
            var list = new List<Occurrence>();
            string find = s.FindText, code = m.Code;
            if (!s.FindOpen || string.IsNullOrEmpty(find)) return list;
            StringComparison comparison = s.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            int tabs = 0, lines = 1, at = 0;
            for (int i = code.IndexOf(find, comparison); i >= 0; i = code.IndexOf(find, i + find.Length, comparison))
            {
                if (s.WholeWord && (WordChar(code, i - 1) || WordChar(code, i + find.Length))) continue;
                for (; at < i; at++)
                {
                    if (code[at] == '\t') tabs++;
                    else if (code[at] == '\n') lines++;
                }
                int start = i + tabs * (CodeStyles.TabWidth - 1);
                int end = ToDisplayIndex(code, i + find.Length);
                list.Add(new() { Start = start, End = end, Line = lines, CodeStart = i });
            }
            return list;
        }

        void DrawFind(Rect r, SerializedProperty property, Model m)
        {
            State s = StateOf(property);
            if (!s.FindOpen) return;
            string key = FieldKey(property), findName = "TinyFind_" + key, replaceName = "TinyReplace_" + key;
            Event e = Event.current;
            string focused = GUI.GetNameOfFocusedControl();
            List<Occurrence> matches = FindMatches(s, m);

            if (e.type == EventType.KeyDown && (focused == findName || focused == replaceName))
            {
                if (e.keyCode == KeyCode.Escape || (e.keyCode == KeyCode.F && ActionKey(e)))
                {
                    e.Use();
                    CloseFind(s, property, matches);
                    return;
                }
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                {
                    e.Use();
                    if (focused == replaceName) ReplaceCurrent(property, m, s, matches);
                    else StepMatch(s, matches.Count, e.shift ? -1 : 1);
                }
                // Enter's character event too: the text field would end its editing on it.
                else if (e.character == '\n' || e.character == '\r') e.Use();
                else if (e.keyCode == KeyCode.H && ActionKey(e))
                {
                    e.Use();
                    s.ReplaceOpen = !s.ReplaceOpen;
                }
            }

            const float small = 26, gap = 2;
            float h = Line, right = r.xMax;
            Rect Take(float width)
            {
                right -= width;
                var rect = new Rect(right, r.y, width, h);
                right -= gap;
                return rect;
            }
            Rect close = Take(20), next = Take(small), previous = Take(small), count = Take(72), word = Take(small), matchCase = Take(small);

            EditorGUI.BeginChangeCheck();
            GUI.SetNextControlName(findName);
            s.FindText = EditorGUI.TextField(new(r.x, r.y, right - r.x, h), s.FindText);
            s.MatchCase = GUI.Toggle(matchCase, s.MatchCase, new GUIContent("Aa", "Match case"), EditorStyles.miniButton);
            s.WholeWord = GUI.Toggle(word, s.WholeWord, new GUIContent("ab", "Whole word"), EditorStyles.miniButton);
            if (EditorGUI.EndChangeCheck())
            {
                s.FindFromCaret = true;
                matches = FindMatches(s, m);
            }
            if (s.FocusFind)
            {
                s.FocusFind = false;
                EditorGUI.FocusTextInControl(findName);
            }
            if (s.FindFromCaret)
            {
                // The first match from the caret (or the selection's start) on.
                s.FindFromCaret = false;
                int caret = Mathf.Min(s.Cursor, s.Select);
                s.FindCurrent = Mathf.Max(0, matches.FindIndex(o => o.Start >= caret));
                s.FindReveal = true;
            }
            s.FindCurrent = matches.Count == 0 ? 0 : Mathf.Clamp(s.FindCurrent, 0, matches.Count - 1);

            string counted = matches.Count > 0 ? (s.FindCurrent + 1) + " of " + matches.Count : s.FindText.Length > 0 ? "No results" : "";
            GUI.Label(count, counted, CodeStyles.Summary);
            using (new EditorGUI.DisabledScope(matches.Count == 0))
            {
                if (GUI.Button(previous, new GUIContent("↑", "Previous match (Shift+Enter)"), EditorStyles.miniButton)) StepMatch(s, matches.Count, -1);
                if (GUI.Button(next, new GUIContent("↓", "Next match (Enter)"), EditorStyles.miniButton)) StepMatch(s, matches.Count, 1);
            }
            if (GUI.Button(close, new GUIContent("×", "Close (Esc)"), EditorStyles.miniButton))
            {
                CloseFind(s, property, matches);
                return;
            }

            if (!s.ReplaceOpen) return;
            float y = r.y + h + Spacing;
            right = r.xMax - 20 - gap;
            var all = new Rect(right - 40, y, 40, h);
            var one = new Rect(all.x - gap - 60, y, 60, h);
            GUI.SetNextControlName(replaceName);
            s.ReplaceText = EditorGUI.TextField(new(r.x, y, one.x - gap - r.x, h), s.ReplaceText);
            using (new EditorGUI.DisabledScope(matches.Count == 0))
            {
                if (GUI.Button(one, new GUIContent("Replace", "Replace this match (Enter in the replace field)"), EditorStyles.miniButton))
                    ReplaceCurrent(property, m, s, matches);
                if (GUI.Button(all, new GUIContent("All", "Replace every match"), EditorStyles.miniButton))
                    ReplaceAll(property, m, s, matches);
            }
        }

        static void StepMatch(State s, int count, int direction)
        {
            if (count == 0) return;
            s.FindCurrent = (s.FindCurrent + direction + count) % count;
            s.FindReveal = true;
            RepaintView();
        }

        /// <summary>Closes the bar; the code gets the focus back with the current match selected.</summary>
        static void CloseFind(State s, SerializedProperty property, List<Occurrence> matches)
        {
            s.FindOpen = s.ReplaceOpen = false;
            if (matches.Count > 0)
            {
                Occurrence o = matches[Mathf.Clamp(s.FindCurrent, 0, matches.Count - 1)];
                s.SelectStart = o.Start;
                s.SelectEnd = o.End;
            }
            GUI.FocusControl("TinyCode_" + FieldKey(property));
            RepaintView();
        }

        void ReplaceCurrent(SerializedProperty property, Model m, State s, List<Occurrence> matches)
        {
            if (matches.Count == 0) return;
            Occurrence o = matches[Mathf.Clamp(s.FindCurrent, 0, matches.Count - 1)];
            // The next match takes the replaced one's index (or the first one, after the last).
            SetCode(property, m, m.Code.Substring(0, o.CodeStart) + s.ReplaceText + m.Code.Substring(o.CodeStart + s.FindText.Length), "Replace");
            if (s.FindCurrent >= matches.Count - 1) s.FindCurrent = 0;
            s.FindReveal = true;
        }

        void ReplaceAll(SerializedProperty property, Model m, State s, List<Occurrence> matches)
        {
            var sb = new System.Text.StringBuilder(m.Code);
            for (int i = matches.Count - 1; i >= 0; i--)
                sb.Remove(matches[i].CodeStart, s.FindText.Length).Insert(matches[i].CodeStart, s.ReplaceText);
            SetCode(property, m, sb.ToString(), "Replace All");
            s.FindCurrent = 0;
        }

        /// <summary>A code change made outside the TextArea, one undo step.</summary>
        void SetCode(SerializedProperty property, Model m, string code, string undoName)
        {
            SerializedProperty codeProp = property.FindPropertyRelative("code");
            codeProp.stringValue = code;
            ShiftBreakpoints(property, m.Code, code);
            StateOf(property).EditedHere = true;
            ApplyAndStop(property, m);
            Undo.SetCurrentGroupName(undoName);
            GUI.changed = true;
        }

        static void DrawFindMatches(Rect codeRect, Rect view, State state, Model m, RowMap rows, GUIStyle style)
        {
            List<Occurrence> matches = FindMatches(state, m);
            if (matches.Count == 0) return;
            var content = new GUIContent(m.Display);
            for (int i = 0; i < matches.Count; i++)
            {
                Occurrence o = matches[i];
                float top = rows.Top(o.Line);
                if (top + CodeLine * 2 < view.y || top > view.yMax) continue;
                Vector2 a = style.GetCursorPixelPosition(codeRect, content, o.Start);
                Vector2 b = style.GetCursorPixelPosition(codeRect, content, o.End);
                float x1 = b.y > a.y + 1 ? codeRect.xMax : b.x;
                EditorGUI.DrawRect(new(a.x, a.y, Mathf.Max(2, x1 - a.x), CodeLine), i == state.FindCurrent ? CurrentMatchColor : MatchColor);
            }
        }

        // ---- Hovered identifier ---------------------------------------------------------------------
        // The mouse over a variable or method name puts a faint box behind every occurrence of the name.

        static Color OccurrenceColor => EditorGUIUtility.isProSkin ? new(1, 1, 1, 0.1f) : new(0, 0, 0, 0.1f);

        /// <summary>The identifier tokens of the code, with their spans in the display text; measured once per text.</summary>
        static List<Occurrence> IdentifiersOf(State s, Model m)
        {
            if (s.IdentifiersOf == m.Code) return s.Identifiers;
            var list = new List<Occurrence>();
            int tabs = 0, at = 0;
            foreach (Token t in Lexer.Tokenize(m.Code, new()))
            {
                if (t.kind != TokenKind.Identifier) continue;
                for (; at < t.span.Start; at++)
                    if (m.Code[at] == '\t') tabs++;
                int start = t.span.Start + tabs * (CodeStyles.TabWidth - 1);
                list.Add(new() { Name = t.text, Start = start, End = start + t.span.Length, Line = t.span.Line });
            }
            s.Identifiers = list;
            s.IdentifiersOf = m.Code;
            return list;
        }

        /// <summary>On mouse events: the identifier under the mouse into state.HoverName, repainting when it changes.</summary>
        static void TrackHoverName(Rect codeRect, Rect view, State state, Model m, GUIStyle style)
        {
            Event e = Event.current;
            // Hover needs mouse-move events; the Inspector doesn't always get them.
            EditorWindow over = EditorWindow.mouseOverWindow;
            if (over != null && view.Contains(e.mousePosition))
            {
                over.wantsMouseMove = true;
                over.wantsMouseEnterLeaveWindow = true;
            }
            if (e.type != EventType.MouseMove && e.type != EventType.MouseDrag && e.type != EventType.MouseUp &&
                e.type != EventType.MouseEnterWindow && e.type != EventType.MouseLeaveWindow) return;

            string name = null;
            if (e.type != EventType.MouseLeaveWindow && GUIUtility.hotControl == 0 && view.Contains(e.mousePosition))
            {
                var content = new GUIContent(m.Display);
                int index = style.GetCursorStringIndex(codeRect, content, e.mousePosition);
                foreach (Occurrence o in IdentifiersOf(state, m))
                {
                    if (o.End < index) continue;
                    if (o.Start <= index)
                    {
                        // The caret index is the nearest gap: the mouse must also be over the name itself.
                        Vector2 a = style.GetCursorPixelPosition(codeRect, content, o.Start);
                        Vector2 b = style.GetCursorPixelPosition(codeRect, content, o.End);
                        Vector2 p = e.mousePosition;
                        if (p.x >= a.x && p.x <= b.x && p.y >= a.y && p.y < a.y + CodeLine) name = o.Name;
                    }
                    break;
                }
            }
            if (name != state.HoverName)
            {
                state.HoverName = name;
                RepaintView();
            }
        }

        static void DrawOccurrences(Rect codeRect, Rect view, State state, Model m, RowMap rows, GUIStyle style)
        {
            if (state.HoverName == null) return;
            var content = new GUIContent(m.Display);
            Color color = OccurrenceColor;
            foreach (Occurrence o in IdentifiersOf(state, m))
            {
                if (o.Name != state.HoverName) continue;
                float top = rows.Top(o.Line);
                if (top + CodeLine * 2 < view.y || top > view.yMax) continue; // a wrapped line's later rows count too
                Vector2 a = style.GetCursorPixelPosition(codeRect, content, o.Start);
                Vector2 b = style.GetCursorPixelPosition(codeRect, content, o.End);
                // A name split by word wrap is boxed to the end of its first row.
                float x1 = b.y > a.y + 1 ? codeRect.xMax : b.x;
                EditorGUI.DrawRect(new(a.x, a.y, x1 - a.x, CodeLine), color);
            }
        }

        void DrawCodeSquiggles(Rect textRect, Model m, GUIStyle style)
        {
            if (m.Result == null) return;
            var content = new GUIContent(m.Display);
            foreach (Diagnostic d in m.Result.Diagnostics)
            {
                int codeStart = Mathf.Clamp(d.Span.Start, 0, m.Code.Length);
                int codeEnd = Mathf.Clamp(codeStart + d.Span.Length, codeStart, m.Code.Length);
                int start = ToDisplayIndex(m.Code, codeStart);
                int lineEnd = m.Display.IndexOf('\n', start);
                if (lineEnd < 0) lineEnd = m.Display.Length;
                int end = Mathf.Min(ToDisplayIndex(m.Code, codeEnd), lineEnd);
                Vector2 a = style.GetCursorPixelPosition(textRect, content, start);
                Vector2 b = style.GetCursorPixelPosition(textRect, content, end);
                // A span that wraps onto the next row is underlined to the end of its first row.
                float x1 = d.Span.Length == 0 || end <= start ? a.x + 8 : b.y > a.y + 1 ? textRect.xMax - 4 : b.x;
                float x0 = d.Span.Length == 0 ? a.x + 1 : a.x;
                Squiggle(x0, Mathf.Max(x1, x0 + 4), a.y + CodeLine - 2, d.IsError ? CodeStyles.ErrorColor : CodeStyles.WarningColor);
            }
        }

        static void Squiggle(float x0, float x1, float y) => Squiggle(x0, x1, y, CodeStyles.ErrorColor);

        static void Squiggle(float x0, float x1, float y, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;
            int k = 0;
            for (float x = x0; x < x1; x += 2, k++)
                EditorGUI.DrawRect(new(x, y + ((k & 1) == 0 ? 0 : 1), 2, 1), color);
        }

        // ---- Value cells ----------------------------------------------------------------------

        /// <summary>
        /// wait Seconds: a progress bar with "1.2 / 2 s", draggable while paused to change the time left.
        /// wait until: the condition's value. A C# coroutine: its name. wait Frame: nothing (spec 4.1).
        /// </summary>
        /// <summary>
        /// A value cell: one pixel taller than its line and nudged up, so neighbours overlap by a pixel. The first
        /// row can't go above the box, so it starts at 0 and is a pixel shorter: its bottom stays where the others' are.
        /// </summary>
        /// <summary>A text field's look for both states of the bool toggle (a text field's "on" state has no background).</summary>
        static GUIStyle BoolFieldStyle
        {
            get
            {
                if (_boolField == null)
                {
                    _boolField = new(EditorStyles.textField);
                    _boolField.onNormal = _boolField.normal;
                    _boolField.onHover = _boolField.hover;
                    _boolField.onActive = _boolField.active;
                    _boolField.onFocused = _boolField.focused;
                }
                return _boolField;
            }
        }

        static GUIStyle _boolField;
        /// <summary>The height of every value field, whatever the code's line height.</summary>
        const float FieldHeight = 18;

        static Rect CellRect(float x, float width, float lineTop, float lineH)
        {
            // Always FieldHeight tall, centered on the text (as the earlier line-high field was), on whole pixels.
            float top = Mathf.Round(lineTop + (lineH - FieldHeight) / 2 + (RowNudge + 0.5f));
            float bottom = top + FieldHeight;
            if (top < 0) top = 0;
            return new(x, top, width, bottom - top);
        }

        /// <summary>The progress bars' height, centred in their cell.</summary>
        const float ProgressBarHeight = 14;

        static GUIStyle _percent;

        /// <summary>
        /// A progress bar: the done part in the state colour (yellow paused, blue running), the rest in a
        /// darker shade of it, and the percentage in the middle.
        /// </summary>
        static void DrawProgressBar(Rect cell, float progress, bool paused, string tooltip = null)
        {
            progress = Mathf.Clamp01(float.IsNaN(progress) ? 0 : progress);
            var bar = new Rect(cell.x, Mathf.Round(cell.y + (cell.height - ProgressBarHeight) / 2), cell.width, ProgressBarHeight);
            if (Event.current.type == EventType.Repaint)
            {
                Color tint = CodeStyles.StateTint(paused);
                Color back = CodeStyles.BoxBackground;
                EditorGUI.DrawRect(bar, Color.Lerp(back, tint, 0.2f));
                EditorGUI.DrawRect(new(bar.x, bar.y, Mathf.Round(bar.width * progress), bar.height), Color.Lerp(back, tint, 0.6f));
            }
            if (_percent == null)
            {
                _percent = new(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, padding = new(0, 0, 0, 0) };
                _percent.normal.textColor = EditorGUIUtility.isProSkin ? Color.white : new(0.1f, 0.1f, 0.1f);
            }
            GUI.Label(bar, new GUIContent(Mathf.FloorToInt(progress * 100 + 1e-4f) + "%", tooltip), _percent);
        }

        /// <summary>
        /// A wait's bar, on its line: wait Seconds (draggable while paused, to change the time left) and a
        /// C# coroutine that reports its progress. The other waits (Frame, until, all, any) have no bar.
        /// </summary>
        void DrawWaitCell(Rect cell, Model m, ActiveWait wait)
        {
            if (wait.kind != WaitKind.Seconds && wait.kind != WaitKind.Coroutine) return;
            bool paused = !m.Running;
            DrawProgressBar(cell, wait.Progress, paused, wait.Text);

            if (!paused || wait.kind != WaitKind.Seconds) return;
            int id = GUIUtility.GetControlID(FocusType.Passive, cell);
            Event e = Event.current;
            EditorGUIUtility.AddCursorRect(cell, MouseCursor.SlideArrow);
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown when e.button == 0 && cell.Contains(e.mousePosition):
                    GUIUtility.hotControl = id;
                    SetElapsed(cell, wait, e.mousePosition.x);
                    e.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    SetElapsed(cell, wait, e.mousePosition.x);
                    e.Use();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    e.Use();
                    break;
            }
        }

        static void SetElapsed(Rect cell, ActiveWait wait, float mouseX)
        {
            float t = Mathf.Clamp01((mouseX - cell.x) / Mathf.Max(1, cell.width));
            wait.Remaining = wait.Duration * (1 - t);
            GUI.changed = true;
        }

        /// <summary>
        /// The variable's value as an input field, never disabled: before, during and after a run,
        /// declared or not. It shows what the variable holds (kept from earlier runs too), or default(T)
        /// before it ever had a value; an edit sets it (see <see cref="Execution.SetValue"/>).
        /// </summary>
        void DrawValueCell(Rect cell, Model m, VariableSymbol symbol, Expression initializer, TinyType type)
        {
            if (symbol == null || type == null) return;
            object value;
            if (m.Run == null || !(m.Run.TryGetShownValue(symbol, out value) || m.Run.TryGetSlot(symbol, out value)))
                value = RuntimeValues.Default(type);

            if (type.Kind == TypeKind.Task)
            {
                // A running task whose block sets 'prog': that, as a bar. Otherwise (finished, no 'prog',
                // or not forked yet) the cell stays empty.
                if (value is ForkTask fork && fork.UsesProgress && fork.IsRunning)
                    DrawProgressBar(cell, fork.Progress, !m.Running, fork.StatusText);
                return;
            }
            if (type.Kind == TypeKind.Reference)
            {
                ObjectPickerField.Draw(cell, value as Object, type.HostType as Type ?? typeof(Object), true, picked =>
                {
                    try { RunOf(m)?.SetValue(symbol, picked); }
                    catch (ArgumentException) { Debug.LogWarning($"TinyLang: {(picked != null ? picked.name : "none")} is not {type.Name}"); }
                });
                return;
            }
            if (type.IsCollection)
            {
                DrawCollectionCell(cell, m, symbol, value, type);
                return;
            }
            if (DrawField(cell, type, value, ValueText.Of(value, type), true, false, out object edited))
            {
                try { RunOf(m)?.SetValue(symbol, edited); }
                catch (ArgumentException) { }
            }
        }

        // ---- Collections --------------------------------------------------------------------

        /// <summary>A List, Set or Map: its item count, and a dropdown at the end that lists the items to see and edit.</summary>
        static void DrawCollectionCell(Rect cell, Model m, VariableSymbol symbol, object value, TinyType type)
        {
            const float buttonWidth = 18;
            int count = Collections.Count(value);
            var label = new Rect(cell.x, cell.y, cell.width - buttonWidth, cell.height);
            var button = new Rect(label.xMax, cell.y, buttonWidth, cell.height);
            using (new EditorGUI.DisabledScope(true))
                EditorGUI.TextField(label, count == 0 ? "empty" : count == 1 ? "1 item" : count + " items");
            if (!GUI.Button(button, "▾", EditorStyles.miniButton)) return;
            // The variable keeps this very collection, so edits in the dropdown are its own.
            Execution run = RunOf(m);
            if (run != null && !run.TryGetSlot(symbol, out _)) run.SetValue(symbol, value);
            PopupWindow.Show(button, new CollectionPopup(value, type));
        }

        /// <summary>
        /// The items of a collection, editable in place: a list's items, a set's items, a map's keys and
        /// values, × to remove one. The last row adds one: + on a List adds its default; a Set or Map
        /// gets its next item (key and value) set up in fields first.
        /// </summary>
        sealed class CollectionPopup : PopupWindowContent
        {
            const float RowHeight = 20, Pad = 4, ButtonWidth = 20, Gap = 2, IndexWidth = 28, Width = 280;
            const int MaxRows = 15;
            /// <summary>The space between the items and the row that adds a new one.</summary>
            const float AddGap = 6;
            readonly object _collection;
            readonly TinyType _type;
            Vector2 _scroll;
            object _newItem, _newValue;
            /// <summary>An item was just added: the new-item field takes the keyboard again.</summary>
            bool _focusNew;
            const string NewItemControl = "TinyLang.NewItem";

            public CollectionPopup(object collection, TinyType type)
            {
                _collection = collection;
                _type = type;
                _newItem = RuntimeValues.Default(type.Kind == TypeKind.Map ? type.KeyType : type.ElementType);
                _newValue = RuntimeValues.Default(type.ElementType);
            }

            int ShownRows => Mathf.Min(MaxRows, Collections.Count(_collection));

            public override Vector2 GetWindowSize() => new(Width, Pad * 2 + AddGap + RowHeight * (ShownRows + 2));

            public override void OnGUI(Rect rect)
            {
                Collections.Snapshot(_collection, out object[] items, out object[] values);
                bool map = _type.Kind == TypeKind.Map, list = _type.Kind == TypeKind.List;
                TinyType itemType = map ? _type.KeyType : _type.ElementType;
                float width = rect.width - Pad * 2;
                GUI.Label(new Rect(Pad, Pad, width, RowHeight), _type.Name, EditorStyles.boldLabel);

                Action change = null;
                var view = new Rect(Pad, Pad + RowHeight, width, RowHeight * ShownRows);
                bool scrolls = items.Length > MaxRows;
                float rowWidth = scrolls ? width - GUI.skin.verticalScrollbar.fixedWidth - Gap : width;
                _scroll = GUI.BeginScrollView(view, _scroll, new Rect(0, 0, rowWidth, RowHeight * items.Length));
                for (int i = 0; i < items.Length; i++)
                {
                    int at = i;
                    object item = items[i];
                    Rect[] cols = Columns(new Rect(0, i * RowHeight, rowWidth, RowHeight), list ? -1 : map ? 2 : 1);
                    if (list) GUI.Label(cols[0], i.ToString());
                    else if (Edit(cols[0], itemType, item, out object edited) && !Has(edited))
                    {
                        if (map) change = () =>
                        {
                            Call("Remove", item);
                            Collections.Set(_collection, edited, values[at], default);
                        };
                        else change = () =>
                        {
                            Call("Remove", item);
                            Call("Add", edited);
                        };
                    }
                    if (list && Edit(cols[1], itemType, item, out object li)) change = () => Collections.Set(_collection, at, li, default);
                    if (map && Edit(cols[1], _type.ElementType, values[i], out object v)) change = () => Collections.Set(_collection, item, v, default);
                    if (GUI.Button(cols[cols.Length - 1], "×", EditorStyles.miniButton))
                        change = () => Call(list ? "RemoveAt" : "Remove", list ? at : item);
                }
                GUI.EndScrollView();

                Rect[] add = Columns(new Rect(Pad, view.yMax + AddGap, width, RowHeight), list ? 0 : map ? 2 : 1);
                GUI.SetNextControlName(NewItemControl);
                if (!list && EditNew(add[0], itemType, _newItem, out object ni)) _newItem = ni;
                if (map && EditNew(add[1], _type.ElementType, _newValue, out object nv)) _newValue = nv;
                if (_focusNew && !list)
                {
                    EditorGUI.FocusTextInControl(NewItemControl);
                    _focusNew = false;
                }
                bool there = !list && Has(_newItem);
                using (new EditorGUI.DisabledScope(there))
                    if (GUI.Button(add[add.Length - 1], new GUIContent("+", there ? "Already there" : "Add"), EditorStyles.miniButton))
                        change = () =>
                        {
                            if (list) Call("Add", RuntimeValues.Default(itemType));
                            else if (map) Collections.Set(_collection, _newItem, _newValue, default);
                            else Call("Add", _newItem);
                            _focusNew = true;
                        };
                if (change == null) return;
                change();
                editorWindow.Repaint();
                RepaintView();
            }

            /// <summary>
            /// A row split into its fields and a button at the end: -1 a list item (index label, field),
            /// 0 the button alone, 1 one field (a set item), 2 two fields (a map's key and value).
            /// </summary>
            static Rect[] Columns(Rect row, int fields)
            {
                var button = new Rect(row.xMax - ButtonWidth, row.y + 1, ButtonWidth, RowHeight - 2);
                float x = row.x, rest = button.x - Gap - x;
                Rect Cell(float w)
                {
                    var r = new Rect(x, row.y + 1, w, RowHeight - 2);
                    x += w + Gap;
                    return r;
                }
                switch (fields)
                {
                    case -1: return [Cell(IndexWidth), Cell(rest - IndexWidth - Gap), button];
                    case 1: return [Cell(rest), button];
                    case 2: return [Cell((rest - Gap) / 2), Cell((rest - Gap) / 2), button];
                    default: return [button];
                }
            }

            bool Has(object item) => (bool)Collections.Call(_type.FindMethods(_type.Kind == TypeKind.Map ? "ContainsKey" : "Contains")[0], [_collection, item], default);

            void Call(string method, object arg) => Collections.Call(_type.FindMethods(method)[0], [_collection, arg], default);

            /// <summary>A field for an int, float, bool, string or vector item; other items as text.</summary>
            static bool Edit(Rect r, TinyType type, object value, out object edited) =>
                DrawField(r, type, value, ValueText.Of(value, type), true, false, out edited);

            /// <summary>The new item's field: a number or text takes each keystroke, so + knows at once whether it is already there.</summary>
            static bool EditNew(Rect r, TinyType type, object value, out object edited) =>
                DrawField(r, type, value, ValueText.Of(value, type), true, false, out edited, false);
        }
        /// <summary>
        /// An input field of the type's kind (a disabled one unless <paramref name="editable"/>); a
        /// disabled text field with <paramref name="text"/> when there is no value or no field for the
        /// type. Returns true when the user changed the value.
        /// </summary>
        static bool DrawField(Rect cell, TinyType type, object value, string text, bool editable, bool grayed, out object edited, bool delayed = true)
        {
            edited = value;
            bool typed = value != null && type != null && (type.Kind == TypeKind.Int || type.Kind == TypeKind.Float ||
                type.Kind == TypeKind.Bool || type.Kind == TypeKind.String || type.Kind == TypeKind.Enum || TinyUnityScript.NumericConstructor(type, -1) != null);
            if (!editable && !grayed)
            {
                // Read-only during a run: looks like the field, but can't be changed (only grayed when no run is active).
                bool isBool = typed && type.Kind == TypeKind.Bool;
                EditorGUI.SelectableLabel(cell, text ?? "", isBool ? BoolFieldStyle : EditorStyles.textField);
                return false;
            }
            using (new EditorGUI.DisabledScope(!editable || !typed))
            {
                if (typed) return TryEditValue(cell, type, value, out edited, delayed) && editable;
                EditorGUI.TextField(cell, text ?? "");
                return false;
            }
        }

        /// <summary>An editable field for a paused value. Returns true when the user changed it.</summary>
        static bool TryEditValue(Rect cell, TinyType type, object value, out object edited, bool delayed = true)
        {
            edited = value;
            EditorGUI.BeginChangeCheck();
            switch (type.Kind)
            {
                case TypeKind.Int: edited = delayed ? EditorGUI.DelayedIntField(cell, (int)value) : EditorGUI.IntField(cell, (int)value); break;
                case TypeKind.Float: edited = delayed ? EditorGUI.DelayedFloatField(cell, (float)value) : EditorGUI.FloatField(cell, (float)value); break;
                case TypeKind.Bool:
                {
                    // A toggle button that looks like an input field, reading true / false.
                    bool b = (bool)value;
                    edited = GUI.Toggle(cell, b, b ? "true" : "false", BoolFieldStyle);
                    break;
                }
                case TypeKind.String: edited = delayed ? EditorGUI.DelayedTextField(cell, (string)value ?? "") : EditorGUI.TextField(cell, (string)value ?? ""); break;
                case TypeKind.Enum:
                {
                    int picked = EditorGUI.Popup(cell, Array.IndexOf(type.EnumValues, value), type.EnumNames);
                    if (picked >= 0) edited = type.EnumValues[picked];
                    break;
                }
                case TypeKind.Value:
                {
                    string text = EditorGUI.DelayedTextField(cell, ValueText.Of(value, type));
                    if (!EditorGUI.EndChangeCheck()) return false;
                    return TryParseLiteral(text, type, out edited);
                }
                default:
                    EditorGUI.EndChangeCheck();
                    return false;
            }
            return EditorGUI.EndChangeCheck();
        }

        /// <summary>Parses "(1, 2.5)" into a value of a type with a numeric constructor of that many parameters.</summary>
        static bool TryParseLiteral(string text, TinyType type, out object value)
        {
            value = null;
            string[] parts = text.Trim().TrimStart('(').TrimEnd(')').Split(',');
            ConstructorSymbol ctor = TinyUnityScript.NumericConstructor(type, parts.Length);
            if (ctor == null || !(ctor.HostData is HostFunction make)) return false;
            object[] args = new object[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float f)) return false;
                if (ctor.Parameters[i] == TinyType.Int)
                {
                    if (f != (int)f) return false;
                    args[i] = (int)f;
                }
                else args[i] = f;
            }
            try { value = make(args); }
            catch (Exception) { return false; }
            return value != null;
        }

        // ---- [Ref] --------------------------------------------------------------------------

        void DrawRefCell(Rect cell, SerializedProperty property, Model m, VariableSymbol symbol)
        {
            if (symbol.Type.IsCollection)
            {
                DrawRefCollectionCell(cell, property, m, symbol);
                return;
            }
            SerializedProperty list = property.FindPropertyRelative("refs");
            int index = FindRef(list, symbol.Name);
            Object current = index >= 0 ? list.GetArrayElementAtIndex(index).FindPropertyRelative("value").objectReferenceValue : null;
            SerializedObject serializedObject = property.serializedObject;
            string listPath = list.propertyPath;
            DrawObjectField(cell, property, symbol.Type, current, picked =>
            {
                // The picker's dropdown calls back after this GUI pass: find the list again.
                serializedObject.Update();
                SerializedProperty list = serializedObject.FindProperty(listPath);
                int i = FindRef(list, symbol.Name);
                if (i < 0)
                {
                    i = list.arraySize;
                    list.InsertArrayElementAtIndex(i);
                    list.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue = symbol.Name;
                }
                SerializedProperty entry = list.GetArrayElementAtIndex(i);
                entry.FindPropertyRelative("value").objectReferenceValue = picked;
                entry.FindPropertyRelative("typeName").stringValue = symbol.Type.Name;
                serializedObject.ApplyModifiedProperties();
                // A run in progress (or ended, until Reset) uses the new object from now on; the refs keep it.
                if (m.Run != null)
                {
                    try { m.Run.SetRef(symbol, picked); }
                    catch (ArgumentException) { }
                }
            });
        }

        /// <summary>A [Ref] List, Set or Map: its item count, and a dropdown at the end that lists its objects to pick.</summary>
        static void DrawRefCollectionCell(Rect cell, SerializedProperty property, Model m, VariableSymbol symbol)
        {
            const float buttonWidth = 18;
            SerializedProperty list = property.FindPropertyRelative("refs");
            int index = FindRef(list, symbol.Name);
            int count = index >= 0 ? list.GetArrayElementAtIndex(index).FindPropertyRelative("items").arraySize : 0;
            var label = new Rect(cell.x, cell.y, cell.width - buttonWidth, cell.height);
            var button = new Rect(label.xMax, cell.y, buttonWidth, cell.height);
            using (new EditorGUI.DisabledScope(true))
                EditorGUI.TextField(label, count == 0 ? "empty" : count == 1 ? "1 item" : count + " items");
            if (GUI.Button(button, "▾", EditorStyles.miniButton))
                PopupWindow.Show(button, new RefCollectionPopup(property.serializedObject, list.propertyPath, symbol, m.Run, m.Field.Script.Language));
        }

        /// <summary>
        /// The objects of a [Ref] List, Set or Map, saved with the field: an object field per item (a Map's
        /// key in front of it), × to remove one, + to add an empty one (a Map's new key is set up first).
        /// A run in progress uses the new items from now on.
        /// </summary>
        sealed class RefCollectionPopup : PopupWindowContent
        {
            const float RowHeight = 20, Pad = 4, ButtonWidth = 20, Gap = 2, IndexWidth = 28, Width = 320;
            const int MaxRows = 15;
            const float AddGap = 6;
            readonly SerializedObject _object;
            readonly string _listPath;
            readonly VariableSymbol _symbol;
            readonly Execution _run;
            readonly TinyLang _language;
            readonly bool _allowSceneObjects;
            Vector2 _scroll;
            object _newKey;

            public RefCollectionPopup(SerializedObject serializedObject, string listPath, VariableSymbol symbol, Execution run, TinyLang language)
            {
                _language = language;
                _object = serializedObject;
                _listPath = listPath;
                _symbol = symbol;
                _run = run;
                _allowSceneObjects = !EditorUtility.IsPersistent(serializedObject.targetObject);
                if (IsMap) _newKey = RuntimeValues.Default(symbol.Type.KeyType);
            }

            TinyType RefType => _symbol.Type;
            bool IsMap => RefType.Kind == TypeKind.Map;

            /// <summary>The field's entry for the variable, or null (with <paramref name="create"/>, a new one).</summary>
            SerializedProperty Entry(bool create = false)
            {
                SerializedProperty list = _object.FindProperty(_listPath);
                int i = FindRef(list, _symbol.Name);
                if (i < 0 && create)
                {
                    i = list.arraySize;
                    list.InsertArrayElementAtIndex(i);
                    SerializedProperty made = list.GetArrayElementAtIndex(i);
                    made.FindPropertyRelative("name").stringValue = _symbol.Name;
                    made.FindPropertyRelative("value").objectReferenceValue = null;
                    made.FindPropertyRelative("items").arraySize = 0;
                    made.FindPropertyRelative("keys").arraySize = 0;
                }
                return i < 0 ? null : list.GetArrayElementAtIndex(i);
            }

            int Count => Entry()?.FindPropertyRelative("items").arraySize ?? 0;

            public override Vector2 GetWindowSize()
            {
                _object.Update();
                return new(Width, Pad * 2 + AddGap + RowHeight * (Mathf.Min(MaxRows, Count) + 2));
            }

            /// <summary>Changes the entry (the object picker calls back after the GUI pass, so it is found again), saves, and gives a run the new collection.</summary>
            void Change(Action<SerializedProperty, SerializedProperty> change)
            {
                _object.Update();
                SerializedProperty entry = Entry(true);
                entry.FindPropertyRelative("typeName").stringValue = RefType.Name;
                SerializedProperty items = entry.FindPropertyRelative("items"), keys = entry.FindPropertyRelative("keys");
                keys.arraySize = IsMap ? items.arraySize : 0;
                change(items, keys);
                _object.ApplyModifiedProperties();
                if (_run != null)
                {
                    var built = new TinyRef();
                    for (int i = 0; i < items.arraySize; i++) built.items.Add(items.GetArrayElementAtIndex(i).objectReferenceValue);
                    for (int i = 0; i < keys.arraySize; i++) built.keys.Add(keys.GetArrayElementAtIndex(i).stringValue);
                    try { _run.SetRef(_symbol, TinyScript.RefValue(_language, RefType, built.HostValue(RefType))); }
                    catch (ArgumentException) { }
                }
                editorWindow?.Repaint();
                RepaintView();
            }

            bool HasKey(SerializedProperty keys, string key)
            {
                for (int i = 0; i < keys.arraySize; i++)
                    if (keys.GetArrayElementAtIndex(i).stringValue == key) return true;
                return false;
            }

            public override void OnGUI(Rect rect)
            {
                _object.Update();
                SerializedProperty entry = Entry();
                SerializedProperty items = entry?.FindPropertyRelative("items"), keys = entry?.FindPropertyRelative("keys");
                int count = items?.arraySize ?? 0;
                float width = rect.width - Pad * 2;
                GUI.Label(new Rect(Pad, Pad, width, RowHeight), RefType.Name, EditorStyles.boldLabel);

                Type objectType = RefType.ElementType.HostType as Type ?? typeof(Object);
                var view = new Rect(Pad, Pad + RowHeight, width, RowHeight * Mathf.Min(MaxRows, count));
                float rowWidth = count > MaxRows ? width - GUI.skin.verticalScrollbar.fixedWidth - Gap : width;
                _scroll = GUI.BeginScrollView(view, _scroll, new Rect(0, 0, rowWidth, RowHeight * count));
                for (int i = 0; i < count; i++)
                {
                    int at = i;
                    var row = new Rect(0, i * RowHeight, rowWidth, RowHeight);
                    var button = new Rect(row.xMax - ButtonWidth, row.y + 1, ButtonWidth, RowHeight - 2);
                    float x = row.x;
                    if (RefType.Kind == TypeKind.List)
                    {
                        GUI.Label(new Rect(x, row.y + 1, IndexWidth, RowHeight - 2), i.ToString());
                        x += IndexWidth + Gap;
                    }
                    else if (IsMap)
                    {
                        float keyWidth = (button.x - Gap - x - Gap) / 2;
                        string keyText = i < keys.arraySize ? keys.GetArrayElementAtIndex(i).stringValue : "";
                        object key = Collections.KeyFromText(RefType.KeyType, keyText);
                        if (TryEditValue(new Rect(x, row.y + 1, keyWidth, RowHeight - 2), RefType.KeyType, key, out object edited))
                        {
                            string text = Collections.KeyToText(RefType.KeyType, edited);
                            if (!HasKey(keys, text)) Change((_, k) => k.GetArrayElementAtIndex(at).stringValue = text);
                        }
                        x += keyWidth + Gap;
                    }
                    Object current = items.GetArrayElementAtIndex(i).objectReferenceValue;
                    ObjectPickerField.Draw(new Rect(x, row.y + 1, button.x - Gap - x, RowHeight - 2), current, objectType, _allowSceneObjects,
                        picked => Change((it, _) => it.GetArrayElementAtIndex(at).objectReferenceValue = picked));
                    if (GUI.Button(button, "×", EditorStyles.miniButton))
                        Change((it, k) =>
                        {
                            // Cleared first: deleting a slot that holds an object would only clear it.
                            it.GetArrayElementAtIndex(at).objectReferenceValue = null;
                            it.DeleteArrayElementAtIndex(at);
                            if (IsMap) k.DeleteArrayElementAtIndex(at);
                        });
                }
                GUI.EndScrollView();

                var add = new Rect(Pad, view.yMax + AddGap, width, RowHeight);
                var addButton = new Rect(add.xMax - ButtonWidth, add.y + 1, ButtonWidth, RowHeight - 2);
                string newKey = null;
                if (IsMap)
                {
                    if (TryEditValue(new Rect(add.x, add.y + 1, (addButton.x - Gap - add.x - Gap) / 2, RowHeight - 2), RefType.KeyType, _newKey, out object nk, false))
                        _newKey = nk;
                    newKey = Collections.KeyToText(RefType.KeyType, _newKey);
                }
                bool there = newKey != null && keys != null && HasKey(keys, newKey);
                using (new EditorGUI.DisabledScope(there))
                    if (GUI.Button(addButton, new GUIContent("+", there ? "Already there" : "Add"), EditorStyles.miniButton))
                        Change((it, k) =>
                        {
                            int i = it.arraySize;
                            it.InsertArrayElementAtIndex(i);
                            it.GetArrayElementAtIndex(i).objectReferenceValue = null;
                            if (!IsMap) return;
                            k.arraySize = i + 1;
                            k.GetArrayElementAtIndex(i).stringValue = newKey;
                        });
            }
        }

        static int FindRef(SerializedProperty list, string name)
        {
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue == name) return i;
            return -1;
        }

        /// <summary>An Object field that only accepts objects of the reference type (an interface: a component or asset implementing it), and its picker lists only those.</summary>
        static void DrawObjectField(Rect cell, SerializedProperty property, TinyType type, Object current, Action<Object> set) =>
            ObjectPickerField.Draw(cell, current, type?.HostType as Type ?? typeof(Object), !EditorUtility.IsPersistent(property.serializedObject.targetObject), set);

        /// <summary>
        /// Keeps the [Ref] objects attached to their lines while code is edited in this drawer: a ref
        /// renamed in place (same type, same position) keeps its object, and deleting a ref's line
        /// removes its object (with Undo). Edits made elsewhere never delete anything: they leave orphans.
        /// </summary>
        void MaintainRefs(SerializedProperty property, Model m)
        {
            if (m.Result == null || !m.Result.Success) return;
            State state = StateOf(property);
            var current = m.Result.Refs.Select(v => new KeyValuePair<string, string>(v.Name, v.Type.Name)).ToList();
            SerializedProperty list = property.FindPropertyRelative("refs");
            bool dirty = false;

            if (state.EditedHere && state.LastRefs != null)
            {
                var removed = new HashSet<string>(state.LastRefs.Select(r => r.Key).Where(n => current.All(c => c.Key != n)));
                for (int i = 0; i < current.Count; i++)
                {
                    string name = current[i].Key;
                    if (state.LastRefs.Any(r => r.Key == name) || FindRef(list, name) >= 0) continue;
                    if (i >= state.LastRefs.Count) continue;
                    KeyValuePair<string, string> old = state.LastRefs[i];
                    if (old.Value != current[i].Value || !removed.Contains(old.Key)) continue;
                    int oldIndex = FindRef(list, old.Key);
                    if (oldIndex < 0) continue;
                    list.GetArrayElementAtIndex(oldIndex).FindPropertyRelative("name").stringValue = name;
                    removed.Remove(old.Key);
                    dirty = true;
                }
                foreach (string name in removed)
                {
                    int index = FindRef(list, name);
                    if (index < 0) continue;
                    list.DeleteArrayElementAtIndex(index);
                    dirty = true;
                }
            }
            state.EditedHere = false;

            foreach (KeyValuePair<string, string> r in current)
            {
                int index = FindRef(list, r.Key);
                if (index < 0) continue;
                SerializedProperty typeProp = list.GetArrayElementAtIndex(index).FindPropertyRelative("typeName");
                if (typeProp.stringValue == r.Value) continue;
                typeProp.stringValue = r.Value;
                dirty = true;
            }
            state.LastRefs = current;
            if (dirty) property.serializedObject.ApplyModifiedProperties();
        }

        // ---- Panel -------------------------------------------------------------------

        void DrawPanel(Rect r, SerializedProperty property, Model m)
        {
            if (m.Panel.Count == 0) return;
            float y = r.y + Spacing;
            float messages = MessageBoxHeight(m);
            if (messages > 0)
            {
                DrawMessages(new(r.x, y, r.width, messages), m);
                y += messages + Spacing;
            }

            // Orphaned [Ref] entries keep their own rows, with the Select / Restore / Delete buttons.
            var style = new GUIStyle(EditorStyles.label) { clipping = TextClipping.Clip };
            style.normal.textColor = CodeStyles.WarningColor;
            foreach (PanelItem item in m.Panel)
            {
                if (item.Kind != ItemKind.Orphan) continue;
                var row = new Rect(r.x, y, r.width, Line);
                const float buttons = 3 * 24;
                GUI.Label(new(row.x, row.y, row.width - buttons, row.height), new GUIContent(item.Text, item.Text), style);
                DrawOrphanButtons(new(row.xMax - buttons, row.y, buttons, row.height), property, m, item.OrphanIndex);
                y += Line + 1;
            }
        }

        /// <summary>
        /// The errors and warnings, one per line, in a read-only box like the code box: the colored
        /// text is drawn behind a selectable (not editable) text area, so the messages can be copied.
        /// With more than one message a foldout collapses the box to their counts.
        /// </summary>
        static void DrawMessages(Rect r, Model m, bool errorsOnly = false)
        {
            EditorGUI.DrawRect(r, CodeStyles.BoxBackground);
            var plain = new System.Text.StringBuilder();
            var rich = new System.Text.StringBuilder();
            int errors = m.Panel.Count(i => Shown(i, errorsOnly) && i.Kind == ItemKind.Error);
            int warnings = MessageCount(m, errorsOnly) - errors;
            float left = 0;
            if (errors + warnings > 1)
            {
                const float arrow = 14;
                bool open = EditorGUI.Foldout(new(r.x + 2, r.y + Pad, arrow, CodeStyles.MessageLineHeight), !MessagesCollapsed, GUIContent.none, true);
                if (open == MessagesCollapsed) MessagesCollapsed = !open;
                left = arrow;
            }
            if (errors + warnings > 1 && MessagesCollapsed)
            {
                void Count(int n, string noun, Color color)
                {
                    if (n == 0) return;
                    string s = n + " " + noun + (n == 1 ? "" : "s");
                    if (plain.Length > 0)
                    {
                        plain.Append(", ");
                        rich.Append(", ");
                    }
                    plain.Append(s);
                    rich.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(color)).Append('>').Append(s).Append("</color>");
                }
                Count(errors, "error", CodeStyles.ErrorColor);
                Count(warnings, "warning", CodeStyles.WarningColor);
            }
            else foreach (PanelItem item in m.Panel)
            {
                if (!Shown(item, errorsOnly)) continue;
                if (plain.Length > 0)
                {
                    plain.Append('\n');
                    rich.Append('\n');
                }
                plain.Append(item.Text);
                string color = "#" + ColorUtility.ToHtmlStringRGB(item.Kind == ItemKind.Error ? CodeStyles.ErrorColor : CodeStyles.WarningColor);
                rich.Append("<color=").Append(color).Append("><noparse>").Append(item.Text).Append("</noparse></color>");
            }
            var text = new Rect(r.x + Pad + left, r.y + Pad, r.width - Pad * 2 - left, r.height - Pad * 2);
            if (Event.current.type == EventType.Repaint)
                CodeStyles.Message.Draw(text, new GUIContent(rich.ToString()), false, false, false, false);
            EditorGUI.SelectableLabel(text, plain.ToString(), CodeStyles.MessageInput);
        }
        void DrawOrphanButtons(Rect r, SerializedProperty property, Model m, int index)
        {
            SerializedProperty list = property.FindPropertyRelative("refs");
            if (index < 0 || index >= list.arraySize) return;
            SerializedProperty entry = list.GetArrayElementAtIndex(index);
            Object value = entry.FindPropertyRelative("value").objectReferenceValue;
            string name = entry.FindPropertyRelative("name").stringValue;
            string typeName = entry.FindPropertyRelative("typeName").stringValue;

            using (new EditorGUI.DisabledScope(value == null))
            {
                if (GUI.Button(new(r.x, r.y, 22, r.height), new GUIContent("→", "Select the stored object")))
                {
                    EditorGUIUtility.PingObject(value);
                    Selection.activeObject = value;
                }
            }
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(typeName)))
            {
                if (GUI.Button(new(r.x + 24, r.y, 22, r.height), new GUIContent("⇑", $"Restore: insert '[Ref] {typeName} {name}' as the first line")))
                {
                    SerializedProperty codeProp = property.FindPropertyRelative("code");
                    codeProp.stringValue = $"[Ref] {typeName} {name}\n" + codeProp.stringValue;
                    ApplyAndStop(property, m);
                }
            }
            if (GUI.Button(new(r.x + 48, r.y, 22, r.height), new GUIContent("×", "Delete the stored entry")))
            {
                list.DeleteArrayElementAtIndex(index);
                property.serializedObject.ApplyModifiedProperties();
            }
        }
    }
}
