using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Tiny.Compiler;
using Tiny.Runtime;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tiny.Editor
{
    /// <summary>
    /// The Inspector of TinyMethod / TinyCoroutine fields (design doc, section 4): a foldout header with
    /// the language, signature and state glyph; a control bar; one box with the [In] / [Out] rows and
    /// the code, a gutter with line numbers and the pointer, and a value column; a resize grip; and an
    /// error panel that appears only when there is something to report.
    /// </summary>
    [CustomPropertyDrawer(typeof(TinyScriptField), true)]
    public sealed class TinyScriptFieldDrawer : PropertyDrawer
    {
        const float Pad = 4;
        const float GutterWidth = 30;
        const float GripHeight = 8;
        const float Spacing = 2;
        const float ButtonHeight = 20;
        const int MinLines = 3;
        const int MaxLines = 200;

        static float Line => EditorGUIUtility.singleLineHeight;
        static float CodeLine => CodeStyles.LineHeight;
        static float RowHeight => Mathf.Max(CodeLine, 16); // rows touch: no spacing between value cells

        sealed class State
        {
            public Vector2 Scroll;
            public List<KeyValuePair<string, string>> LastRefs; // (name, type) of the last good compile
            public bool EditedHere;
            public int DragStartLines;
            public float DragStartY;
            /// <summary>The code box had keyboard focus at the last repaint.</summary>
            public bool CodeFocused;
            /// <summary>Panel rows while the code box has focus: frozen, so typing never changes the drawer's height.</summary>
            public int PanelRows;
        }

        static readonly Dictionary<string, State> States = new Dictionary<string, State>();

        // Test hooks: focus a code box by its control name, and the focused control at the last repaint.
        internal static string FocusRequest;
        internal static string LastRepaintFocus;

        static State StateOf(SerializedProperty p)
        {
            string key = p.serializedObject.targetObject.GetEntityId() + "/" + p.propertyPath;
            if (!States.TryGetValue(key, out State s)) States[key] = s = new State();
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
            public TinyScriptField Field;
            public CompiledScript Script;
            public CompileResult Result;
            public string SignatureError;
            public TinyType[] InTypes, OutTypes;
            public string Code;
            public int HeaderLines;
            public int HeaderChars;
            public Execution Run; // the last run, if it belongs to the runnable script
            /// <summary>What runs: the current code, or the last version that compiled while the code is broken.</summary>
            public CompiledScript Runnable;
            /// <summary>Row value cells, drawn after the code box (see DrawRow).</summary>
            public readonly List<Action> Deferred = new List<Action>();
            public State State;
            public readonly List<PanelItem> Panel = new List<PanelItem>();
            public readonly Dictionary<int, VariableDeclaration> DeclarationsByLine = new Dictionary<int, VariableDeclaration>();
            public int CodeLineCount;

            public bool HasErrors => SignatureError != null || (Result != null && !Result.Success);
            /// <summary>A TinyMethod run in the Inspector only exists between steps, so it is always paused.</summary>
            public bool Paused => Run != null && Run.Status == ExecutionStatus.Running && (Field.Kind == ScriptKind.Method || Run.IsPaused);
            public bool Running => Run != null && Run.Status == ExecutionStatus.Running && !Paused;
            public bool Active => Run != null && Run.Status == ExecutionStatus.Running;
        }

        // ---- Model ----------------------------------------------------------------------------

        Model Build(SerializedProperty property)
        {
            if (!(PropertyUtil.GetTargetObject(property) is TinyScriptField field)) return null;
            var m = new Model { Field = field, State = StateOf(property) };

            if (field.RowsNeedSync(fieldInfo))
            {
                Object target = property.serializedObject.targetObject;
                Undo.RecordObject(target, "Update TinyLang signature rows");
                field.SyncRows(fieldInfo);
                EditorUtility.SetDirty(target);
                if (PrefabUtility.IsPartOfPrefabInstance(target)) PrefabUtility.RecordPrefabInstancePropertyModifications(target);
                property.serializedObject.Update();
            }

            field.TryGetSignature(out m.InTypes, out m.OutTypes, out _);
            m.Script = field.GetCompiled();
            m.Result = field.LastCompileResult;
            m.SignatureError = field.SignatureError;
            m.Code = field.Code ?? "";
            string source = TinyScriptField.BuildSource(field.Inputs, field.Outputs, m.Code, out m.HeaderLines);
            m.HeaderChars = source.Length - m.Code.Length;
            m.CodeLineCount = 1;
            foreach (char c in m.Code) if (c == '\n') m.CodeLineCount++;

            Execution run = field.LastRun;
            // A paused run follows edited code as soon as it compiles again (spec 5.3).
            if (run != null && m.Script != null && run.Program != m.Script && run.Status == ExecutionStatus.Running)
                run = field.GetExecution(m.Script);
            // While the code doesn't compile (in the middle of an edit) the last version that did keeps
            // running: ▶ / ⏭ / ■ work on it, and the run follows the edit once it compiles again.
            m.Runnable = m.Script ?? field.LastGood;
            if (run != null && m.Runnable != null && run.Program == m.Runnable && run.Status != ExecutionStatus.NotStarted) m.Run = run;

            if (m.Result != null) CollectDeclarations(m.Result.Script.Statements, m);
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
                    int line = d.Span.Line - m.HeaderLines;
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

        string WhereIs(Model m, int sourceLine)
        {
            if (sourceLine > m.HeaderLines) return "Line " + (sourceLine - m.HeaderLines);
            int index = sourceLine - 1;
            var ins = m.Field.Inputs;
            if (index < ins.Count) return "[In] " + ins[index].name;
            index -= ins.Count;
            var outs = m.Field.Outputs;
            return index >= 0 && index < outs.Count ? "[Out] " + outs[index].name : "Signature";
        }

        void BuildPanel(Model m)
        {
            if (m.SignatureError != null) m.Panel.Add(new PanelItem { Kind = ItemKind.Error, Text = "✕ " + m.SignatureError });
            if (m.Result != null)
            {
                foreach (Diagnostic d in m.Result.Diagnostics)
                    m.Panel.Add(new PanelItem
                    {
                        Kind = d.IsError ? ItemKind.Error : ItemKind.Warning,
                        Text = (d.IsError ? "✕ " : "⚠ ") + WhereIs(m, d.Line) + ": " + d.Message,
                    });

                var declared = new HashSet<string>(m.Result.UniRefs.Select(v => v.Name));
                IReadOnlyList<TinyUniRef> refs = m.Field.UniRefs;
                for (int i = 0; i < refs.Count; i++)
                {
                    TinyUniRef r = refs[i];
                    if (string.IsNullOrEmpty(r.name) || declared.Contains(r.name)) continue;
                    string obj = r.value != null ? $" ({r.value.name})" : "";
                    m.Panel.Add(new PanelItem { Kind = ItemKind.Orphan, Text = $"⚠ Orphaned @UniRef '{r.name}'{obj}: no line declares it", OrphanIndex = i });
                }
            }
            if (m.Run != null && m.Run.Status == ExecutionStatus.Failed && m.Run.Error != null)
                m.Panel.Add(new PanelItem { Kind = ItemKind.Error, Text = "✕ Runtime error, " + WhereIs(m, m.Run.Error.Line) + ": " + m.Run.Error.Message });
        }

        // ---- Height ---------------------------------------------------------------------------

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (property.serializedObject.isEditingMultipleObjects) return Line * 2 + Spacing;
            if (!property.isExpanded) return Line;
            Model m = Build(property);
            if (m == null) return Line;
            return Line + Spacing + ButtonHeight + Spacing + BoxHeight(m) + PanelHeight(m) + Spacing;
        }

        static int VisibleLines(Model m) => Mathf.Clamp(m.Field.VisibleLines, MinLines, MaxLines);

        const float SeparatorGap = 3;

        /// <summary>The [In] / [Out] rows and the separator line under them.</summary>
        static float RowsHeight(Model m)
        {
            int rows = m.Field.Inputs.Count + m.Field.Outputs.Count;
            return rows == 0 ? 0 : rows * RowHeight + SeparatorGap;
        }

        /// <summary>The rows and the visible code lines share one scroll view; the grip is under it.</summary>
        static float BoxHeight(Model m) => RowsHeight(m) + VisibleLines(m) * CodeLine + GripHeight;

        const string ValueWidthPref = "Tiny.ValueColumnWidth";

        /// <summary>The value column's width: set with the splitter, remembered for every TinyLang field.</summary>
        static float ValueWidth(float innerWidth)
        {
            float saved = EditorPrefs.GetFloat(ValueWidthPref, -1);
            float w = saved > 0 ? saved : innerWidth * 0.36f;
            return Mathf.Clamp(w, 40, Mathf.Max(40, innerWidth - GutterWidth - 60));
        }

        /// <summary>
        /// Rows of the error panel. While the code box has focus the count is frozen at what it was
        /// when typing began: errors that come and go mid-edit never change the drawer's height (which
        /// would take the keyboard focus away). They show as squiggles and in the value column meanwhile.
        /// </summary>
        static int PanelRows(Model m) => m.State.CodeFocused ? m.State.PanelRows : m.Panel.Count;

        static float PanelHeight(Model m) => PanelRows(m) == 0 ? 0 : Spacing * 2 + PanelRows(m) * (Line + 1);

        // ---- Drawing --------------------------------------------------------------------------

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            try
            {
                if (property.serializedObject.isEditingMultipleObjects)
                {
                    EditorGUI.LabelField(new Rect(position.x, position.y, position.width, Line), label);
                    EditorGUI.HelpBox(new Rect(position.x, position.y + Line, position.width, Line), "TinyLang fields can't be edited on several objects at once", MessageType.None);
                    return;
                }

                Model m = Build(property);
                var headerRect = new Rect(position.x, position.y, position.width, Line);
                property.isExpanded = EditorGUI.Foldout(headerRect, property.isExpanded, label, true);
                if (m == null) return;
                DrawSummary(headerRect, m);
                if (!property.isExpanded) return;

                int indent = EditorGUI.indentLevel;
                Rect body = EditorGUI.IndentedRect(new Rect(position.x, position.y + Line + Spacing, position.width, position.height - Line - Spacing));
                EditorGUI.indentLevel = 0;
                try
                {
                    MaintainUniRefs(property, m);
                    float y = body.y;
                    DrawControls(new Rect(body.x, y, body.width, ButtonHeight), property, m);
                    y += ButtonHeight + Spacing;
                    float boxHeight = BoxHeight(m);
                    DrawBox(new Rect(body.x, y, body.width, boxHeight), property, m);
                    y += boxHeight + Spacing;
                    DrawPanel(new Rect(body.x, y, body.width, PanelHeight(m)), property, m);
                }
                finally
                {
                    EditorGUI.indentLevel = indent;
                }
            }
            finally
            {
                EditorGUI.EndProperty();
            }
        }

        static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);

        void DrawSummary(Rect headerRect, Model m)
        {
            string types(TinyType[] ts) => ts == null ? "?" : string.Join(", ", ts.Select(t => t == null ? "?" : t.Name));
            string signature = types(m.InTypes);
            if (m.OutTypes != null && m.OutTypes.Length > 0) signature += " → " + types(m.OutTypes);
            if (m.InTypes != null && m.InTypes.Length == 0) signature = signature.TrimStart();

            string glyph;
            if (m.HasErrors) glyph = $"<color={Hex(CodeStyles.ErrorColor)}>✕</color>";
            else if (m.Paused) glyph = $"<color={Hex(CodeStyles.PausedTint)}>❚❚</color>";
            else if (m.Running) glyph = $"<color={Hex(CodeStyles.RunningTint)}>▶</color>";
            else glyph = $"<color={Hex(CodeStyles.RunningTint)}>✓</color>";

            string lang;
            try { lang = m.Field.Language.DisplayName; }
            catch (Exception) { lang = m.Field.LanguageType.Name; }
            string text = lang + " · " + (m.Field.Kind == ScriptKind.Coroutine ? "coroutine · " : "") +
                          (signature.Length > 0 ? signature + " · " : "") + glyph;

            var style = new GUIStyle(CodeStyles.Summary) { richText = true };
            float x = headerRect.x + EditorGUIUtility.labelWidth;
            GUI.Label(new Rect(x, headerRect.y, headerRect.xMax - x, headerRect.height), text, style);
        }

        // ---- Controls -------------------------------------------------------------------------

        void DrawControls(Rect r, SerializedProperty property, Model m)
        {
            const float w = 44;
            bool compiled = m.Runnable != null;
            bool paused = m.Paused, running = m.Running;
            bool coroutine = m.Field.Kind == ScriptKind.Coroutine;

            string runTip = paused ? "Continue" : running ? "Running" : "Run with the [In] values";
            if (Button(new Rect(r.x, r.y, w, r.height), "▶", runTip, compiled && !running, running ? CodeStyles.RunningTint : (Color?)null))
                Act(property, m, run =>
                {
                    if (coroutine)
                    {
                        if (run.Status == ExecutionStatus.Running) run.Continue();
                        else Begin(m, run, false);
                        return;
                    }
                    if (run.Status != ExecutionStatus.Running) run.Start(m.Field.EditorInputs(run.Program));
                    run.RunToEnd();
                });

            // A TinyMethod never waits, so its Inspector run is always paused or done: there is nothing to pause.
            if (Button(new Rect(r.x + w + 2, r.y, w, r.height), "❚❚", coroutine ? "Pause" : "Pause (a TinyMethod run is always paused or done)",
                    coroutine && running, paused ? CodeStyles.PausedTint : (Color?)null) && running)
                m.Run.Pause();

            if (Button(new Rect(r.x + 2 * (w + 2), r.y, w, r.height), "▶|", m.Active ? "Step: run one statement (a wait ends at once)" : "Step: start and stop before the first statement", compiled, null))
                Act(property, m, run =>
                {
                    if (run.Status != ExecutionStatus.Running)
                    {
                        if (coroutine) Begin(m, run, true);
                        else run.Start(m.Field.EditorInputs(run.Program));
                        return;
                    }
                    run.Pause();
                    run.Step();
                });
            if (Button(new Rect(r.x + 3 * (w + 2) + 8, r.y, w, r.height), "↺", "Reset values: stop and clear the run values", m.Run != null, null))
            {
                m.Field.ClearRun();
                GUI.changed = true;
            }
            if (Button(new Rect(r.xMax - w, r.y, w, r.height), "■", "Stop", m.Active, null))
                m.Run.Stop();
        }

        /// <summary>Starts an Inspector run of a coroutine, ticked by the editor (in real time) until it ends.</summary>
        static void Begin(Model m, Execution run, bool paused)
        {
            run.Start(m.Field.EditorInputs(run.Program));
            if (paused) run.Pause();
            m.Field.StartTicking(run, null);
        }

        static bool Button(Rect r, string text, string tooltip, bool enabled, Color? highlight)
        {
            using (new EditorGUI.DisabledScope(!enabled && highlight == null))
            {
                Color old = GUI.backgroundColor;
                if (highlight.HasValue) GUI.backgroundColor = highlight.Value;
                bool clicked = GUI.Button(r, new GUIContent(text, tooltip));
                GUI.backgroundColor = old;
                return clicked;
            }
        }

        void Act(SerializedProperty property, Model m, Action<Execution> action)
        {
            property.serializedObject.ApplyModifiedProperties();
            CompiledScript script = m.Field.GetRunnable();
            if (script == null) return;
            Execution run = m.Field.GetExecution(script);
            action(run);
            GUI.changed = true;
        }

        // ---- The box: rows and code -----------------------------------------------------------

        void DrawBox(Rect box, SerializedProperty property, Model m)
        {
            State state = m.State;
            EditorGUI.DrawRect(box, CodeStyles.BoxBackground);
            float lineH = CodeLine;
            float innerWidth = box.width - 14; // the vertical scrollbar is always there: no control appears mid-typing
            float valueWidth = ValueWidth(innerWidth);
            float rowsHeight = RowsHeight(m);
            var view = new Rect(box.x, box.y, box.width, box.height - GripHeight);
            float contentHeight = rowsHeight + Mathf.Max(m.CodeLineCount, VisibleLines(m)) * lineH;

            // One scroll view for the rows and the code.
            state.Scroll = GUI.BeginScrollView(view, state.Scroll, new Rect(0, 0, innerWidth, contentHeight), false, true);
            try
            {
                if (rowsHeight > 0)
                {
                    float y = 0;
                    SerializedProperty ins = property.FindPropertyRelative("inputs");
                    SerializedProperty outs = property.FindPropertyRelative("outputs");
                    for (int i = 0; i < m.Field.Inputs.Count && i < ins.arraySize; i++, y += RowHeight)
                        DrawRow(new Rect(0, y, innerWidth, RowHeight), valueWidth, property, ins.GetArrayElementAtIndex(i), m, false, i);
                    for (int i = 0; i < m.Field.Outputs.Count && i < outs.arraySize; i++, y += RowHeight)
                        DrawRow(new Rect(0, y, innerWidth, RowHeight), valueWidth, property, outs.GetArrayElementAtIndex(i), m, true, i);
                    EditorGUI.DrawRect(new Rect(0, y + 1, innerWidth, 1), CodeStyles.Separator);
                }
                DrawCode(rowsHeight, innerWidth, valueWidth, view.height, property, m);
                foreach (Action deferred in m.Deferred) deferred();
                m.Deferred.Clear();
            }
            finally
            {
                GUI.EndScrollView();
            }

            DrawSplitter(new Rect(box.x, box.y, innerWidth, view.height), innerWidth, valueWidth);
            DrawGrip(new Rect(box.x, view.yMax, box.width, GripHeight), property, m);
        }

        /// <summary>A draggable line between the code and the value column.</summary>
        static void DrawSplitter(Rect area, float innerWidth, float valueWidth)
        {
            float x = area.x + innerWidth - valueWidth - 7;
            var handle = new Rect(x - 2, area.y, 5, area.height);
            int id = GUIUtility.GetControlID(FocusType.Passive);
            EditorGUIUtility.AddCursorRect(handle, MouseCursor.ResizeHorizontal);
            Event e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.Repaint:
                    EditorGUI.DrawRect(new Rect(x, area.y, 1, area.height), CodeStyles.Separator);
                    break;
                case EventType.MouseDown when e.button == 0 && handle.Contains(e.mousePosition):
                    GUIUtility.hotControl = id;
                    e.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    float w = innerWidth - (e.mousePosition.x - area.x) - 7;
                    EditorPrefs.SetFloat(ValueWidthPref, Mathf.Clamp(w, 40, Mathf.Max(40, innerWidth - GutterWidth - 60)));
                    e.Use();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    e.Use();
                    break;
            }
        }

        void DrawRow(Rect r, float valueWidth, SerializedProperty property, SerializedProperty row, Model m, bool output, int index)
        {
            TinyType[] types = output ? m.OutTypes : m.InTypes;
            TinyType type = types != null && index < types.Length ? types[index] : null;
            SerializedProperty nameProp = row.FindPropertyRelative("name");
            SerializedProperty valueProp = row.FindPropertyRelative("value");
            bool isRef = type != null && type.Kind == TypeKind.Reference;

            float x = r.x + GutterWidth;
            float textRight = r.xMax - valueWidth - 8;
            GUIStyle text = CodeStyles.RowText;

            string side = output ? "[Out]" : "[In]";
            string typeName = type != null ? type.Name : row.FindPropertyRelative("typeName").stringValue;
            float w = text.CalcSize(new GUIContent(side + " " + typeName + " ")).x;
            GUI.Label(new Rect(x, r.y, w, r.height), CodeStyles.Colored(side, CodeStyles.SideHex) + " " + CodeStyles.Colored(typeName, CodeStyles.TypeHex), text);
            x += w;

            // Name: edited inline. The type is locked: it comes from the C# signature.
            float nameWidth = Mathf.Max(24, CodeStyles.RowField.CalcSize(new GUIContent(nameProp.stringValue)).x + 8);
            EditorGUI.BeginChangeCheck();
            string newName = EditorGUI.TextField(new Rect(x, r.y, Mathf.Min(nameWidth, textRight - x), r.height), nameProp.stringValue, CodeStyles.RowField);
            if (EditorGUI.EndChangeCheck())
            {
                nameProp.stringValue = newName.Trim();
                ApplyAndStop(property, m);
            }
            x += nameWidth;

            float eq = text.CalcSize(new GUIContent(" = ")).x;
            GUI.Label(new Rect(x, r.y, eq, r.height), CodeStyles.Colored(" = ", CodeStyles.PlainHex), text);
            x += eq;

            int sourceLine = (output ? m.Field.Inputs.Count : 0) + index + 1;
            if (isRef)
            {
                GUI.Label(new Rect(x, r.y, Mathf.Max(0, textRight - x), r.height), CodeStyles.Colored("@UniRef", CodeStyles.UniRefHex), text);
            }
            else
            {
                var valueRect = new Rect(x, r.y, Mathf.Max(20, textRight - x), r.height);
                EditorGUI.BeginChangeCheck();
                string newValue = EditorGUI.TextField(valueRect, valueProp.stringValue, CodeStyles.RowField);
                if (EditorGUI.EndChangeCheck())
                {
                    valueProp.stringValue = newValue;
                    ApplyAndStop(property, m);
                }
                if (HasErrorOnLine(m, sourceLine))
                    Squiggle(valueRect.x, Mathf.Min(valueRect.xMax, valueRect.x + CodeStyles.RowField.CalcSize(new GUIContent(valueProp.stringValue)).x + 4), valueRect.yMax - 2);
            }
            if (HasErrorOnLine(m, sourceLine) && isRef) Squiggle(r.x + GutterWidth, textRight, r.yMax - 3);

            // Value column
            var cell = new Rect(r.xMax - valueWidth - 4, r.y, valueWidth, r.height);
            VariableSymbol symbol = null;
            HeaderRow headerRow = null;
            CompiledScript rowsScript = m.Script ?? m.Runnable; // rows match by position, so the last good version serves while broken
            if (rowsScript != null)
            {
                IReadOnlyList<VariableSymbol> list = output ? rowsScript.Outputs : rowsScript.Inputs;
                if (index < list.Count) symbol = list[index];
                IReadOnlyList<HeaderRow> rows = output ? rowsScript.OutputRows : rowsScript.InputRows;
                if (index < rows.Count) headerRow = rows[index];
            }

            // Drawn after the code box: a value cell becomes an editable field while paused, and controls
            // drawn before the code box must not change in number, or the code box would lose the keyboard focus.
            SerializedProperty refProp = isRef && !output ? row.FindPropertyRelative("reference") : null;
            m.Deferred.Add(() =>
            {
                if (refProp != null)
                {
                    DrawObjectField(cell, property, type, refProp.objectReferenceValue, picked =>
                    {
                        refProp.objectReferenceValue = picked;
                        property.serializedObject.ApplyModifiedProperties();
                    });
                    return;
                }
                DrawValueCell(cell, m, symbol, headerRow?.Default, type);
            });
        }

        static bool HasErrorOnLine(Model m, int sourceLine) =>
            m.Result != null && m.Result.Errors.Any(d => d.Line == sourceLine);

        /// <summary>Touching the code pauses the run (spec 5.3); it follows the edit once the code compiles.</summary>
        void ApplyAndStop(SerializedProperty property, Model m)
        {
            property.serializedObject.ApplyModifiedProperties();
            if (m.Active) m.Run.Pause();
        }

        /// <summary>The code: drawn inside the box's scroll view, from <paramref name="top"/> down.</summary>
        void DrawCode(float top, float innerWidth, float valueWidth, float viewHeight, SerializedProperty property, Model m)
        {
            State state = m.State;
            float lineH = CodeLine;
            int visible = VisibleLines(m);
            float contentHeight = Mathf.Max(m.CodeLineCount, visible) * lineH;
            {
                var textRect = new Rect(GutterWidth, top, Mathf.Max(40, innerWidth - GutterWidth - valueWidth - 10), contentHeight);
                HashSet<int> pointerLines = PointerLines(m, out HashSet<int> forkLines);

                int first = Mathf.Max(0, Mathf.FloorToInt((state.Scroll.y - top) / lineH));
                int last = Mathf.Min(m.CodeLineCount, first + Mathf.CeilToInt(viewHeight / lineH) + 1);
                for (int i = first; i < last; i++)
                {
                    var g = new Rect(0, top + i * lineH, GutterWidth, lineH);
                    GUI.Label(g, (i + 1).ToString(CultureInfo.InvariantCulture), CodeStyles.Gutter);
                    // One ▶ per level (the main flow, and inside each running fork block); a hollow ▷
                    // marks a line whose forked task is still running.
                    bool pointer = pointerLines.Contains(i + 1);
                    if (pointer || forkLines.Contains(i + 1))
                    {
                        var p = new GUIStyle(CodeStyles.Gutter) { alignment = TextAnchor.UpperLeft, padding = new RectOffset(2, 0, 0, 0) };
                        p.normal.textColor = m.Paused ? CodeStyles.PausedTint : CodeStyles.RunningTint;
                        GUI.Label(g, pointer ? "▶" : "▷", p);
                    }
                }

                // While paused, the main pointer can be dragged (or clicked) to another statement (spec 5.3).
                // The id is taken in every state, so the controls after it (the code box) keep their ids:
                // keyboard focus is tied to them.
                int dragId = GUIUtility.GetControlID(FocusType.Passive);
                if (m.Paused)
                {
                    var gutterRect = new Rect(0, top, GutterWidth, contentHeight);
                    EditorGUIUtility.AddCursorRect(gutterRect, MouseCursor.MoveArrow);
                    Event ev = Event.current;
                    switch (ev.GetTypeForControl(dragId))
                    {
                        case EventType.MouseDown when ev.button == 0 && gutterRect.Contains(ev.mousePosition):
                            GUIUtility.hotControl = dragId;
                            MovePointerTo(m, ev.mousePosition.y - top);
                            ev.Use();
                            break;
                        case EventType.MouseDrag when GUIUtility.hotControl == dragId:
                            MovePointerTo(m, ev.mousePosition.y - top);
                            ev.Use();
                            break;
                        case EventType.MouseUp when GUIUtility.hotControl == dragId:
                            GUIUtility.hotControl = 0;
                            ev.Use();
                            break;
                    }
                }

                // Highlighted text behind, the real (invisible-text) TextArea on top.
                string schemaCode = m.Code;
                LanguageSchema schema = null;
                try { schema = m.Field.Language.Schema; }
                catch (Exception) { }
                if (Event.current.type == EventType.Repaint)
                    CodeStyles.Code.Draw(textRect, new GUIContent(CodeStyles.Highlight(schemaCode, schema)), false, false, false, false);

                string controlName = "TinyCode_" + property.serializedObject.targetObject.GetEntityId() + "_" + property.propertyPath;
                string code = m.Code;
                bool changed = false;
                Event e = Event.current;
                if (e.type == EventType.KeyDown && GUI.GetNameOfFocusedControl() == controlName && (e.keyCode == KeyCode.Tab || e.character == '\t'))
                {
                    if (e.keyCode == KeyCode.Tab && GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl) is TextEditor te)
                    {
                        te.ReplaceSelection("    ");
                        code = te.text;
                        changed = true;
                    }
                    e.Use();
                }

                GUI.SetNextControlName(controlName);
                EditorGUI.BeginChangeCheck();
                string edited = GUI.TextArea(textRect, code, CodeStyles.CodeInput);
                if (FocusRequest == controlName)
                {
                    FocusRequest = null;
                    GUI.FocusControl(controlName);
                }
                if (e.type == EventType.Repaint)
                {
                    string focused = GUI.GetNameOfFocusedControl();
                    bool nowFocused = focused == controlName;
                    if (nowFocused && !state.CodeFocused) state.PanelRows = m.Panel.Count; // freeze the height while typing
                    state.CodeFocused = nowFocused;
                    if (focused == controlName || LastRepaintFocus == controlName) LastRepaintFocus = focused;
                }
                if (EditorGUI.EndChangeCheck() || changed)
                {
                    SerializedProperty codeProp = property.FindPropertyRelative("code");
                    codeProp.stringValue = changed ? code : edited;
                    state.EditedHere = true;
                    ApplyAndStop(property, m);
                }

                if (e.type == EventType.Repaint) DrawCodeSquiggles(textRect, m);

                // Value column, one cell per declaration line
                float cellX = innerWidth - valueWidth - 4;
                foreach (KeyValuePair<int, VariableDeclaration> kv in m.DeclarationsByLine)
                {
                    int line = kv.Key;
                    if (line < 1 || line - 1 < first - 1 || line - 1 > last) continue;
                    var cell = new Rect(cellX, top + (line - 1) * lineH, valueWidth, lineH);
                    VariableDeclaration d = kv.Value;
                    if (d.Symbol == null) continue;
                    if (d.Initializer is UniRefExpression) DrawUniRefCell(cell, property, m, d.Symbol);
                    else DrawValueCell(cell, m, d.Symbol, d.Initializer, d.Symbol.Type);
                }

                // A line with an error and no value cell shows the error there (useful while typing).
                if (m.Result != null && e.type == EventType.Repaint)
                {
                    var shown = new HashSet<int>();
                    var errorStyle = new GUIStyle(CodeStyles.Cell) { alignment = TextAnchor.MiddleLeft };
                    errorStyle.normal.textColor = CodeStyles.ErrorColor;
                    foreach (Diagnostic d in m.Result.Errors)
                    {
                        int line = d.Line - m.HeaderLines;
                        if (line < 1 || m.DeclarationsByLine.ContainsKey(line) || !shown.Add(line)) continue;
                        errorStyle.Draw(new Rect(cellX, top + (line - 1) * lineH, valueWidth, lineH), new GUIContent("✕ " + d.Message), false, false, false, false);
                    }
                }

                // The current wait shows its progress on its own line.
                ActiveWait wait = m.Run?.CurrentWait;
                if (wait != null)
                {
                    int line = wait.Statement.Span.Line - m.HeaderLines;
                    if (line >= 1 && !m.DeclarationsByLine.ContainsKey(line))
                        DrawWaitCell(new Rect(cellX, top + (line - 1) * lineH, valueWidth, lineH), m, wait);
                }
            }
        }

        static HashSet<int> PointerLines(Model m, out HashSet<int> forkLines)
        {
            var pointers = new HashSet<int>();
            forkLines = new HashSet<int>();
            if (!m.Active) return pointers;
            Statement s = m.Run.CurrentStatement;
            if (s != null) pointers.Add(s.Span.Line - m.HeaderLines);
            foreach (ForkTask t in m.Run.Tasks)
            {
                if (!t.IsRunning) continue;
                forkLines.Add(t.ForkStatement.Span.Line - m.HeaderLines);
                if (t.Fork.Body != null && t.Flow.CurrentStatement != null)
                    pointers.Add(t.Flow.CurrentStatement.Span.Line - m.HeaderLines);
            }
            return pointers;
        }

        static void MovePointerTo(Model m, float y)
        {
            int line = Mathf.FloorToInt(y / CodeLine) + 1;
            Statement target = m.Run.StatementAtLine(line + m.HeaderLines);
            if (target == null || target == m.Run.CurrentStatement) return;
            if (m.Run.MovePointer(target)) GUI.changed = true;
        }

        void DrawCodeSquiggles(Rect textRect, Model m)
        {
            if (m.Result == null) return;
            var content = new GUIContent(m.Code);
            GUIStyle style = CodeStyles.CodeInput;
            foreach (Diagnostic d in m.Result.Diagnostics)
            {
                if (d.Line <= m.HeaderLines) continue;
                int start = Mathf.Clamp(d.Span.Start - m.HeaderChars, 0, m.Code.Length);
                int lineEnd = m.Code.IndexOf('\n', start);
                if (lineEnd < 0) lineEnd = m.Code.Length;
                int end = Mathf.Min(start + d.Span.Length, lineEnd);
                Vector2 a = style.GetCursorPixelPosition(textRect, content, start);
                float x1 = d.Span.Length == 0 || end <= start ? a.x + 8 : style.GetCursorPixelPosition(textRect, content, end).x;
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
                EditorGUI.DrawRect(new Rect(x, y + ((k & 1) == 0 ? 0 : 1), 2, 1), color);
        }

        // ---- Value cells ----------------------------------------------------------------------

        /// <summary>
        /// WaitSeconds: a progress bar with "1.2 / 2 s", draggable while paused to change the time left.
        /// WaitUntil: the condition's value. A C# coroutine: its name. WaitFrame: nothing (spec 4.1).
        /// </summary>
        void DrawWaitCell(Rect cell, Model m, ActiveWait wait)
        {
            if (wait.Kind == WaitKind.Frame) return;
            bool paused = m.Paused;
            if (wait.Kind != WaitKind.Seconds && wait.Kind != WaitKind.All && wait.Kind != WaitKind.Any && wait.Kind != WaitKind.Coroutine)
            {
                GUI.Label(cell, wait.Text, CodeStyles.Cell);
                return;
            }

            var fill = new Rect(cell.x, cell.y, cell.width * wait.Progress, cell.height);
            EditorGUI.DrawRect(fill, paused ? CodeStyles.PausedTint * new Color(1, 1, 1, 0.45f) : CodeStyles.RunningTint * new Color(1, 1, 1, 0.45f));
            GUI.Label(cell, wait.Text, CodeStyles.Cell);

            if (!paused || wait.Kind != WaitKind.Seconds) return;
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

        /// <summary>Runtime (green / yellow), default, or "-" (spec 4.5).</summary>
        void DrawValueCell(Rect cell, Model m, VariableSymbol symbol, Expression initializer, TinyType type)
        {
            if (symbol != null && m.Run != null && m.Run.TryGetShownValue(symbol, out object value))
            {
                bool paused = m.Paused;
                // No cell background (cells touch): the runtime color is the text color, green while running, yellow while paused.
                // Paused and in scope: the editable field fills the whole cell (and is the only thing drawn).
                if (paused && m.Run.TryGetValue(symbol, out _) && IsEditable(symbol.Type))
                {
                    if (TryEditValue(cell, symbol.Type, value, out object edited))
                    {
                        try { m.Run.SetValue(symbol, edited); }
                        catch (ArgumentException) { }
                    }
                    return;
                }
                if (value is TaskHandle task)
                {
                    // A task: its status text over a progress bar.
                    float progress = task.IsRunning ? task.Progress : 1;
                    EditorGUI.DrawRect(new Rect(cell.x, cell.y, cell.width * progress, cell.height),
                        (paused ? CodeStyles.PausedTint : CodeStyles.RunningTint) * new Color(1, 1, 1, 0.45f));
                    GUI.Label(cell, new GUIContent(task.StatusText, task.StatusText), CodeStyles.Cell);
                    return;
                }
                if (symbol.Type.Kind == TypeKind.Reference)
                {
                    using (new EditorGUI.DisabledScope(true))
                        EditorGUI.ObjectField(cell, value as Object, typeof(Object), true);
                    return;
                }
                var runtimeStyle = new GUIStyle(CodeStyles.Cell);
                runtimeStyle.normal.textColor = paused ? CodeStyles.PausedTint : CodeStyles.RunningTint;
                GUI.Label(cell, new GUIContent(ValueText.Of(value, symbol.Type)), runtimeStyle);
                return;
            }

            string text = DefaultText(initializer, type);
            var style = new GUIStyle(CodeStyles.Cell);
            style.normal.textColor = CodeStyles.Muted;
            GUI.Label(cell, text, style);
        }

        /// <summary>The shown default: the constant initializer's value, default(T) when there is none, otherwise "-".</summary>
        static string DefaultText(Expression initializer, TinyType type)
        {
            if (type == null) return "-";
            if (initializer == null) return ValueText.Of(RuntimeValues.Default(type), type) is string s && s.Length > 0 ? s : (type == TinyType.String ? "" : "-");
            if (initializer is LiteralExpression lit)
            {
                object v = lit.Value;
                if (lit.Kind == LiteralKind.Int && type == TinyType.Float) v = (float)(int)v;
                return ValueText.Of(v, lit.Kind == LiteralKind.Int && type == TinyType.Float ? TinyType.Float : LiteralType(lit));
            }
            if (initializer is VectorExpression vec && vec.Elements.All(el => el is LiteralExpression l && (l.Kind == LiteralKind.Int || l.Kind == LiteralKind.Float)))
            {
                return "(" + string.Join(", ", vec.Elements.Select(el =>
                {
                    object v = ((LiteralExpression)el).Value;
                    return ValueText.Float(v is int i ? i : (float)v);
                })) + ")";
            }
            return "-";
        }

        static TinyType LiteralType(LiteralExpression lit)
        {
            switch (lit.Kind)
            {
                case LiteralKind.Int: return TinyType.Int;
                case LiteralKind.Float: return TinyType.Float;
                case LiteralKind.Bool: return TinyType.Bool;
                default: return TinyType.String;
            }
        }

        /// <summary>An editable field for a paused value. Returns true when the user changed it.</summary>
        static bool IsEditable(TinyType type) =>
            type.Kind == TypeKind.Int || type.Kind == TypeKind.Float || type.Kind == TypeKind.Bool ||
            type.Kind == TypeKind.String || type.Kind == TypeKind.Vector2 || type.Kind == TypeKind.Vector3;

        static bool TryEditValue(Rect cell, TinyType type, object value, out object edited)
        {
            edited = value;
            GUIStyle field = CodeStyles.CellField;
            EditorGUI.BeginChangeCheck();
            switch (type.Kind)
            {
                case TypeKind.Int: edited = EditorGUI.DelayedIntField(cell, (int)value, field); break;
                case TypeKind.Float: edited = EditorGUI.DelayedFloatField(cell, (float)value, field); break;
                case TypeKind.Bool:
                    // The whole cell is the toggle; it shows true / false like the other cells.
                    edited = GUI.Toggle(cell, (bool)value, (bool)value ? "true" : "false", CodeStyles.Cell);
                    break;
                case TypeKind.String: edited = EditorGUI.DelayedTextField(cell, (string)value ?? "", field); break;
                case TypeKind.Vector2:
                case TypeKind.Vector3:
                {
                    string text = EditorGUI.DelayedTextField(cell, value.ToString(), field);
                    if (!EditorGUI.EndChangeCheck()) return false;
                    return TryParseVector(text, type, out edited);
                }
                default:
                    EditorGUI.EndChangeCheck();
                    return false;
            }
            return EditorGUI.EndChangeCheck();
        }

        static bool TryParseVector(string text, TinyType type, out object value)
        {
            value = null;
            string[] parts = text.Trim().TrimStart('(').TrimEnd(')').Split(',');
            int n = type.Kind == TypeKind.Vector2 ? 2 : 3;
            if (parts.Length != n) return false;
            var f = new float[n];
            for (int i = 0; i < n; i++)
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out f[i])) return false;
            value = n == 2 ? (object)new TinyVector2(f[0], f[1]) : new TinyVector3(f[0], f[1], f[2]);
            return true;
        }

        // ---- @UniRef --------------------------------------------------------------------------

        void DrawUniRefCell(Rect cell, SerializedProperty property, Model m, VariableSymbol symbol)
        {
            SerializedProperty list = property.FindPropertyRelative("uniRefs");
            int index = FindRef(list, symbol.Name);
            Object current = index >= 0 ? list.GetArrayElementAtIndex(index).FindPropertyRelative("value").objectReferenceValue : null;
            DrawObjectField(cell, property, symbol.Type, current, picked =>
            {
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
                property.serializedObject.ApplyModifiedProperties();
            });
        }

        static int FindRef(SerializedProperty list, string name)
        {
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue == name) return i;
            return -1;
        }

        /// <summary>An Object field that only accepts objects of the reference type (an interface: a component or asset implementing it).</summary>
        static void DrawObjectField(Rect cell, SerializedProperty property, TinyType type, Object current, Action<Object> set)
        {
            Type host = type?.HostType as Type;
            Type fieldType = host != null && typeof(Object).IsAssignableFrom(host) ? host : typeof(Object);
            bool allowScene = !EditorUtility.IsPersistent(property.serializedObject.targetObject);
            EditorGUI.BeginChangeCheck();
            Object picked = EditorGUI.ObjectField(cell, current, fieldType, allowScene);
            if (!EditorGUI.EndChangeCheck()) return;
            if (picked != null && host != null && !host.IsInstanceOfType(picked))
            {
                Component c = picked is GameObject go ? go.GetComponent(host) : (picked as Component)?.GetComponent(host);
                if (c == null)
                {
                    Debug.LogWarning($"TinyLang: {picked.name} is not {type.Name}");
                    return;
                }
                picked = c;
            }
            set(picked);
        }

        /// <summary>
        /// Keeps the @UniRef objects attached to their lines while code is edited in this drawer: a ref
        /// renamed in place (same type, same position) keeps its object, and deleting a ref's line
        /// removes its object (with Undo). Edits made elsewhere never delete anything: they leave orphans.
        /// </summary>
        void MaintainUniRefs(SerializedProperty property, Model m)
        {
            if (m.Result == null || !m.Result.Success) return;
            State state = StateOf(property);
            var current = m.Result.UniRefs.Select(v => new KeyValuePair<string, string>(v.Name, v.Type.Name)).ToList();
            SerializedProperty list = property.FindPropertyRelative("uniRefs");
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

        // ---- Grip and panel -------------------------------------------------------------------

        void DrawGrip(Rect r, SerializedProperty property, Model m)
        {
            State state = StateOf(property);
            int id = GUIUtility.GetControlID(FocusType.Passive);
            EditorGUIUtility.AddCursorRect(r, MouseCursor.ResizeVertical);
            Event e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.Repaint:
                    float cx = r.center.x;
                    EditorGUI.DrawRect(new Rect(cx - 10, r.y + 2, 20, 1), CodeStyles.Muted);
                    EditorGUI.DrawRect(new Rect(cx - 10, r.y + 4, 20, 1), CodeStyles.Muted);
                    break;
                case EventType.MouseDown:
                    if (e.button == 0 && r.Contains(e.mousePosition))
                    {
                        GUIUtility.hotControl = id;
                        state.DragStartY = e.mousePosition.y;
                        state.DragStartLines = VisibleLines(m);
                        e.Use();
                    }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id)
                    {
                        // Snaps to whole lines.
                        int lines = Mathf.Clamp(state.DragStartLines + Mathf.RoundToInt((e.mousePosition.y - state.DragStartY) / CodeLine), MinLines, MaxLines);
                        SerializedProperty p = property.FindPropertyRelative("visibleLines");
                        if (p.intValue != lines)
                        {
                            p.intValue = lines;
                            property.serializedObject.ApplyModifiedProperties();
                        }
                        e.Use();
                    }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id)
                    {
                        GUIUtility.hotControl = 0;
                        e.Use();
                    }
                    break;
            }
        }

        void DrawPanel(Rect r, SerializedProperty property, Model m)
        {
            int rows = PanelRows(m);
            if (rows == 0) return;
            float y = r.y + Spacing;
            var style = new GUIStyle(EditorStyles.label) { clipping = TextClipping.Clip };
            for (int i = 0; i < rows; i++)
            {
                if (i >= m.Panel.Count) break; // fewer problems than frozen rows: the rest stays empty
                PanelItem item = m.Panel[i];
                if (i == rows - 1 && m.Panel.Count > rows)
                    item = new PanelItem { Kind = ItemKind.Error, Text = $"… {m.Panel.Count - rows + 1} more (shown when you leave the code)" };
                var row = new Rect(r.x, y, r.width, Line);
                style.normal.textColor = item.Kind == ItemKind.Error ? CodeStyles.ErrorColor : CodeStyles.WarningColor;
                float buttons = item.Kind == ItemKind.Orphan ? 3 * 24 : 0;
                GUI.Label(new Rect(row.x, row.y, row.width - buttons, row.height), new GUIContent(item.Text, item.Text), style);
                if (item.Kind == ItemKind.Orphan) DrawOrphanButtons(new Rect(row.xMax - buttons, row.y, buttons, row.height), property, m, item.OrphanIndex);
                y += Line + 1;
            }
        }

        void DrawOrphanButtons(Rect r, SerializedProperty property, Model m, int index)
        {
            SerializedProperty list = property.FindPropertyRelative("uniRefs");
            if (index < 0 || index >= list.arraySize) return;
            SerializedProperty entry = list.GetArrayElementAtIndex(index);
            Object value = entry.FindPropertyRelative("value").objectReferenceValue;
            string name = entry.FindPropertyRelative("name").stringValue;
            string typeName = entry.FindPropertyRelative("typeName").stringValue;

            using (new EditorGUI.DisabledScope(value == null))
            {
                if (GUI.Button(new Rect(r.x, r.y, 22, r.height), new GUIContent("→", "Select the stored object")))
                {
                    EditorGUIUtility.PingObject(value);
                    Selection.activeObject = value;
                }
            }
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(typeName)))
            {
                if (GUI.Button(new Rect(r.x + 24, r.y, 22, r.height), new GUIContent("⇑", $"Restore: insert '{typeName} {name} = @UniRef' as the first line")))
                {
                    SerializedProperty codeProp = property.FindPropertyRelative("code");
                    codeProp.stringValue = $"{typeName} {name} = @UniRef\n" + codeProp.stringValue;
                    ApplyAndStop(property, m);
                }
            }
            if (GUI.Button(new Rect(r.x + 48, r.y, 22, r.height), new GUIContent("×", "Delete the stored entry")))
            {
                list.DeleteArrayElementAtIndex(index);
                property.serializedObject.ApplyModifiedProperties();
            }
        }
    }
}
