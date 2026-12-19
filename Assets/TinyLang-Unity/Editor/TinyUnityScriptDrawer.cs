using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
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
	/// The Inspector of TinyUnityMethod / TinyUnityCoroutine / TinyUnityObservable / TinyUnityEvent fields (design doc, section 4): a foldout header with
	/// the language, signature and state glyph; a control bar; one box with the code (its in / out
	/// rows are lines of it), a gutter with line numbers and the pointer, and a value column; a resize
	/// grip; and an error panel that appears only when there is something to report.
	/// </summary>
	[CustomPropertyDrawer(typeof(TinyUnityScript), true)]
	[NoAutoStaticsCleanup]
	public sealed partial class TinyUnityScriptDrawer : PropertyDrawer
	{
		const float _pad = 4;

		/// <summary>The pointer column (▶), between the breakpoints and the numbers: never over a number.</summary>
		const float _pointerWidth = 14;

		/// <summary>The breakpoint column, left of the line numbers and the pointer.</summary>
		const float _breakWidth = 14;

		/// <summary>Moves the breakpoint dots, the pointers and the value fields onto the text's middle.</summary>
		const float _rowNudge = -1;

		/// <summary>The line numbers' column: as wide as the highest number's digits, in the code font.</summary>
		static float NumberWidth(int lineCount)
		{
			int digits = Mathf.Max(1, lineCount).ToString(CultureInfo.InvariantCulture).Length;
			// CalcSize includes the gutter style's right padding.
			return CodeStyles.Gutter.CalcSize(new GUIContent(new string('0', digits))).x + 2;
		}

		/// <summary>The pointer and number columns.</summary>
		static float GutterWidth(int lineCount) => _pointerWidth + NumberWidth(lineCount);

		/// <summary>Everything left of the code: the breakpoint column and the gutter.</summary>
		static float LeftWidth(int lineCount) => _breakWidth + GutterWidth(lineCount);

		const float _spacing = 2;
		const float _buttonHeight = 20;
		const int _minLines = 3;
		const int _maxLines = 200;

		static float Line => EditorGUIUtility.singleLineHeight;
		static float CodeLine => CodeStyles.LineHeight;

		sealed class State
		{
			public Vector2 scroll;

			// The variables table's own scroll.
			public Vector2 varScroll;
			/// <summary>The caret and selection end in the variables table's text (see VarsText).</summary>
			public int varCursor, varSelect;
			public List<KeyValuePair<string, string>> lastRefs; // (name, type) of the last good compile
			public bool editedHere;
			public int dragStartLines;
			public Vector2 dragStart;
			public float dragStartValueWidth;

			public bool gripDragging;

			// The focused code area's caret and selection in the last pass.
			public int cursor, select;

			// Where the caret goes after the undo or redo just made of one of this field's edits (-1: none).
			public int undoCursor = -1, undoSelect;

			// Undo grouping of code edits (see RecordCodeEdit).
			public int burstGroup = -1;
			public double burstTime;
			public EditKind burstKind;
			public int burstEnd;
			public int seenUndo;

			public bool burstSingle;

			// The breakpoint-column line under the mouse in the last pass (0: none).
			public int breakHover;

			// The same for the pointer column (with the numbers).
			public int pointerHover;

			// The mouse left the window (until it moves in it again).
			public bool mouseOut;

			// Horizontal scroll of the code: shown when the longest line is wider than the code column.
			public bool hScrollShown;
			public float hScroll, hScrollView, hScrollContent;

			public int hScrollCaret = -1;

			// The caret and text the vertical scroll last followed (see DrawCode).
			public int vScrollCaret = -1;

			// The main pointer's line the code last followed (-1: none; see CodeStyles.FollowPointer).
			public int followLine = -1;

			// The compiled script that line is in: an edit (a new script) moves the pointer without scrolling.
			public CompiledScript followScript;

			public string vScrollText;

			// The identifiers of the code (see IdentifiersOf), and the one the caret is in (null: none).
			public List<Occurrence> identifiers;
			public string identifiersOf;

			public string caretName;

			// Find / replace (Ctrl+F / Ctrl+H): the bar above the code box, and its current match. Whether the bar and
			// the replace row are open and the Aa / ab options are shared by every field, for this editor session only.
			public bool findOpen { get => _findOpen; set => _findOpen = value; }
			public bool replaceOpen { get => _replaceOpen; set => _replaceOpen = value; }
			public bool matchCase { get => _matchCase; set => _matchCase = value; }
			public bool wholeWord { get => _wholeWord; set => _wholeWord = value; }
			public string findText = "", replaceText = "";

			public int findCurrent;

			// Pick the current match from the caret; scroll it into view; focus the find field (all in the next pass).
			public bool findFromCaret, findReveal, focusFind, focusReplace;

			// A selection to put in the variables table once it has focus again (after the bar closes); -1: none.
			public int selectStart = -1, selectEnd;

			// The caret request (see RequestCaret): display indices, -1: none; and the text to show with it (null: as it is).
			public int requestCursor = -1, requestSelect;
			public string requestText;

			// Word wrap: the rows of each line, measured for this text, width and font size.
			public RowMap rows;
			public string rowsText;
			public float rowsWidth;
			public int rowsFont;

			// Word wrap: the characters a row of the code column holds, measured in the last repaint.
			public int wrapColumns;
		}

		/// <summary>An identifier in the code: its name, its span in the display text and its line (1-based).</summary>
		struct Occurrence
		{
			public string name;
			public int start, end, line;

			/// <summary>The start in the code (where a tab is one character).</summary>
			public int codeStart;
		}

		/// <summary>Where each code line starts in screen rows: one row per line, more for a wrapped line.</summary>
		sealed class RowMap(int[] start)
		{
			/// <summary>Start[i]: the first row of line i + 1; Start[LineCount]: the number of rows.</summary>
			public readonly int[] start = start;

			public int LineCount => start.Length - 1;
			public int Total => start[LineCount];
			public float Top(int line) => start[Mathf.Clamp(line - 1, 0, LineCount)] * CodeLine;

			/// <summary>The line (1-based) that holds the row; the last line for rows below the code.</summary>
			public int LineAtRow(int row)
			{
				int lo = 0, hi = LineCount - 1;
				while (lo < hi)
				{
					int mid = (lo + hi + 1) / 2;
					if (start[mid] <= row) lo = mid;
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
			if (_plainRows != null && _plainRows.LineCount == lineCount) return _plainRows;
			
			int[] start = new int[lineCount + 1];
			for (int i = 0; i <= lineCount; i++) start[i] = i;
			_plainRows = new RowMap(start);

			return _plainRows;
		}

		/// <summary>The field's rows: measured when word wrap is on (see <see cref="MeasureRows"/>), one per line otherwise.</summary>
		static RowMap RowsOf(State s, Model m)
		{
			// The code changed (an edit in the last pass): measured again at once, at the last measured width. Falling
			// back to one row per line until the next Repaint made the content shorter for a pass, and the scroll
			// view clamped the scroll to it: near the end of a long script the view jumped up with every new line.
			if (!CodeStyles.WordWrap || s.rows == null) return PlainRows(m.codeLineCount);
			if (s.rowsText == m.display) return s.rows;
			
			s.rows = MeasureRows(m.display, m.codeLineCount, s.rowsWidth, CodeStyles.CodeEdit(false));
			s.rowsText = m.display;

			return s.rows;
		}

		/// <summary>The row of each line start, from the wrapped TextArea's own layout.</summary>
		static RowMap MeasureRows(string display, int lineCount, float width, GUIStyle style)
		{
			int[] start = new int[lineCount + 1];
			GUIContent content = new(display);
			Rect rect = new(0, 0, width, 100000);
			float y0 = style.GetCursorPixelPosition(rect, content, 0).y;

			int line = 0;
			for (int i = 0; i < display.Length && line < lineCount - 1; i++)
			{
				if (display[i] != '\n' || i > 0 && display[i - 1] == _softMark) continue;
				line++;
				start[line] = Mathf.Max(start[line - 1] + 1, Row(i + 1));
			}

			for (int l = line + 1; l < lineCount; l++) start[l] = start[l - 1] + 1;
			start[lineCount] = Mathf.Max(start[lineCount - 1] + 1, Row(display.Length) + 1);
			return new RowMap(start);

			int Row(int index) =>
				Mathf.RoundToInt((style.GetCursorPixelPosition(rect, content, index).y - y0) / CodeLine);
		}

		static readonly Dictionary<string, State> _states = new();

		static State StateOf(SerializedProperty p)
		{
			// A SerializedObject disposed in the middle of a GUI pass (the Inspector was rebuilt) has no target.
			Object target = null;
			try { target = p.serializedObject.targetObject; }
			catch (NullReferenceException) { }

			if (target == null) return new State();
			string key = target.GetEntityId() + "/" + p.propertyPath;
			if (!_states.TryGetValue(key, out State s)) _states[key] = s = new State();
			return s;
		}

		enum ItemKind { Error, Warning, Orphan }

		sealed class PanelItem
		{
			public ItemKind kind;
			public string text;
			public int orphanIndex = -1;
		}

		/// <summary>Everything the drawer needs for one frame.</summary>
		sealed class Model
		{
			public TinyUnityScript field;
			public CompiledScript script;
			public CompileResult result;
			public string signatureError;
			public TinyType[] inTypes, outTypes;

			/// <summary>The C# tuple element names of the signature (null where a value has none).</summary>
			public string[] inNames, outNames;

			public string code;

			/// <summary>The code as the code box edits it: every tab as two no-break spaces (see <see cref="ToDisplay"/>).</summary>
			public string display;

			public Execution run; // the last run, if it belongs to the current compiled script
			public readonly List<PanelItem> panel = new();
			public ScriptLines lines;
			public Dictionary<int, VariableDeclaration> declarationsByLine => lines.declarations;
			public Dictionary<int, HeaderRow> rowsByLine => lines.headers;
			public int codeLineCount;
			public string varsText;

			public bool HasErrors => signatureError != null || (result != null && !result.Success);

			/// <summary>A TinyUnityMethod run in the Inspector only exists between steps, so it is always paused.</summary>
			public bool Paused => run != null && run.Status == ExecutionStatus.Running &&
			                      (!@field.Script.Kind.RunsOverTime() || run.IsPaused);

			public bool Running => run != null && run.Status == ExecutionStatus.Running && !Paused;
			public bool Active => run != null && run.Status == ExecutionStatus.Running;

			/// <summary>A paused run whose code no longer compiles: it can only be stopped.</summary>
			public Execution broken;
		}

		// ---- Model ----------------------------------------------------------------------------

		Model Build(SerializedProperty property)
		{
			if (!(PropertyUtil.GetTargetObject(property) is TinyUnityScript field)) return null;
			Model m = new() { field = field };

			field.Script.TryGetSignature(out m.inTypes, out m.outTypes, out _);
			try
			{
				TupleShape.ReadNames(fieldInfo, field.Script.InputShape, field.Script.OutputShape, out m.inNames,
					out m.outNames);
			}
			catch (Exception) { m.inNames = m.outNames = null; }

			field.Script.SetSignatureNames(m.inNames, m.outNames);
			m.script = field.Script.GetCompiled();
			m.result = field.Script.LastCompileResult;
			m.signatureError = field.Script.SignatureError;
			m.code = field.Code ?? "";
			_wrapColumns = CodeStyles.WordWrap ? StateOf(property).wrapColumns : 0;
			m.display = ToDisplay(m.code);
			m.codeLineCount = 1;
			foreach (char c in m.code)
				if (c == '\n')
					m.codeLineCount++;

			Execution run = field.Script.Execution;
			// A run (paused, or only its values) follows edited code as soon as it compiles again (spec 5.3).
			if (run != null && m.script != null && run.Program != m.script)
				run = field.Script.GetExecution(m.script);
			if (run != null && m.script != null && run.Program == m.script) m.run = run;
			// While the code doesn't compile, the run waits (paused) on its old version.
			if (run != null && m.script == null && run.Status == ExecutionStatus.Running) m.broken = run;

			m.lines = new ScriptLines(m.result);

			// Before the panel: a link renamed in the code keeps its object at once, never shown as orphaned for a pass.
			MaintainRefs(property, m);
			BuildPanel(m);
			return m;
		}

		void BuildPanel(Model m)
		{
			if (m.signatureError != null)
				m.panel.Add(new PanelItem
					{ kind = ItemKind.Error, text = m.signatureError });
			if (m.result != null)
			{
				foreach (Diagnostic d in m.result.Diagnostics)
					m.panel.Add(new PanelItem
					{
						kind = d.IsError ? ItemKind.Error : ItemKind.Warning,
						text = "Line " + d.Line + ": " + d.Message,
					});

				HashSet<string> declared = new(m.result.Refs.Select(v => v.name));
				IReadOnlyList<TinyRef> refs = m.field.Refs;
				for (int i = 0; i < refs.Count; i++)
				{
					TinyRef r = refs[i];
					if (string.IsNullOrEmpty(r.name) || declared.Contains(r.name)) continue;
					string obj = r.value != null ? $" ({r.value.name})" :
						r.items is { Count: > 0 } ? $" ({r.items.Count} items)" : "";
					m.panel.Add(new PanelItem
					{
						kind = ItemKind.Orphan, text = $"Orphaned link '{r.name}'{obj}: no line declares it",
						orphanIndex = i
					});
				}
			}

			if (m.run != null && m.run.Status == ExecutionStatus.Failed && m.run.Error != null)
				m.panel.Add(new PanelItem
				{
					kind = ItemKind.Error, text = "Runtime error, Line " + m.run.Error.Line + ": " + m.run.Error.message
				});
		}

		// ---- Height ---------------------------------------------------------------------------

		public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
		{
			if (property.serializedObject.isEditingMultipleObjects) return Line * 2 + _spacing;
			Model m = Build(property);
			if (m == null) return Line;
			// The errors (not the warnings) stay visible when the field is folded.
			if (!property.isExpanded)
				return Line + (MessageBoxHeight(m, true) > 0 ? _spacing + MessageBoxHeight(m, true) + _spacing : 0);
			State s = StateOf(property);
			return Line + _spacing + _buttonHeight + _spacing + FindHeight(s) + BoxHeight(m, s) + PanelHeight(m) + _spacing;
		}

		static int VisibleLines(Model m) => Mathf.Clamp(m.field.VisibleLines, _minLines, _maxLines);

		static readonly System.Reflection.PropertyInfo _currentView =
			typeof(EditorWindow).Assembly.GetType("UnityEditor.GUIView")?.GetProperty("current",
				System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public |
				System.Reflection.BindingFlags.NonPublic);

		/// <summary>
		/// True in an editor view's own OnGUI. Unity also calls the drawer to look up tooltips, outside any
		/// view: there nothing may be repainted, and layout state isn't updated.
		/// </summary>
		static bool InEditorView => _currentView == null || _currentView.GetValue(null) != null;

		static void RepaintView()
		{
			if (InEditorView) HandleUtility.Repaint();
		}

		static float BoxHeight(Model m, State s) =>
			_pad + VisibleLines(m) * CodeLine + (s.hScrollShown && CodeStyles.View != CodeView.Variables ? _hScrollHeight : 0) + _pad;

		/// <summary>The horizontal scrollbar under the code, shown when a line is longer than the code column.</summary>
		const float _hScrollHeight = 12;

		/// <summary>Whether the messages box shows the item: errors always, warnings only when not errorsOnly.</summary>
		static bool Shown(PanelItem i, bool errorsOnly) =>
			errorsOnly ? i.kind == ItemKind.Error : i.kind != ItemKind.Orphan;

		static int MessageCount(Model m, bool errorsOnly = false) => m.panel.Count(i => Shown(i, errorsOnly));
		static int OrphanCount(Model m) => m.panel.Count(i => i.kind == ItemKind.Orphan);

		const string _messagesCollapsedPref = "TinyLang.MessagesCollapsed";

		/// <summary>The errors and warnings box shows one summary line (for every field, kept between sessions).</summary>
		static bool MessagesCollapsed
		{
			get => EditorPrefs.GetBool(_messagesCollapsedPref, false);
			set => EditorPrefs.SetBool(_messagesCollapsedPref, value);
		}

		/// <summary>The errors and warnings box: one line (in the default editor font) per message, one when collapsed.</summary>
		static float MessageBoxHeight(Model m, bool errorsOnly = false)
		{
			int n = MessageCount(m, errorsOnly);
			int lines = n > 1 && MessagesCollapsed ? 1 : n;
			return n == 0 ? 0 : lines * CodeStyles.MessageLineHeight + _pad * 2;
		}

		static float PanelHeight(Model m)
		{
			float h = MessageBoxHeight(m) > 0 ? _spacing + MessageBoxHeight(m) : 0;
			int orphans = OrphanCount(m);
			if (orphans > 0) h += _spacing + orphans * (Line + 1);
			return h > 0 ? h + _spacing : 0;
		}

		// ---- Drawing --------------------------------------------------------------------------

		public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
		{
			EditorGUI.BeginProperty(position, label, property);
			try
			{
				if (property.serializedObject.isEditingMultipleObjects)
				{
					EditorGUI.LabelField(new Rect(position.x, position.y, position.width, Line), label);
					EditorGUI.HelpBox(new Rect(position.x, position.y + Line, position.width, Line),
						"TinyLang fields can't be edited on several objects at once", MessageType.None);
					return;
				}

				Model m = Build(property);
				Rect headerRect = new(position.x, position.y, position.width, Line);
				property.isExpanded = EditorGUI.Foldout(headerRect, property.isExpanded, label, true);
				if (m == null) return;
				DrawSummary(headerRect, m);
				if (!property.isExpanded)
				{
					float h = MessageBoxHeight(m, true);
					if (h > 0)
					{
						int folded = EditorGUI.indentLevel;
						Rect r = EditorGUI.IndentedRect(new Rect(position.x, position.y + Line + _spacing, position.width,
							h));
						EditorGUI.indentLevel = 0;
						try { DrawMessages(r, m, true); }
						finally { EditorGUI.indentLevel = folded; }
					}

					return;
				}

				int indent = EditorGUI.indentLevel;
				Rect body = EditorGUI.IndentedRect(new Rect(position.x, position.y + Line + _spacing, position.width,
					position.height - Line - _spacing));
				EditorGUI.indentLevel = 0;
				try
				{
					float y = body.y;
					DrawControls(new Rect(body.x, y, body.width, _buttonHeight), property, m);
					y += _buttonHeight + _spacing;
					float findHeight = FindHeight(StateOf(property));
					float boxHeight = BoxHeight(m, StateOf(property));
					// The box before the find bar above it: the code's control id then stays the same when the bar
					// opens or closes, so the focus given back to it on closing lands on it.
					DrawBox(new Rect(body.x, y + findHeight, body.width, boxHeight), property, m);
					DrawFind(new Rect(body.x, y, body.width, findHeight), property, m);
					y += findHeight + boxHeight + _spacing;
					DrawPanel(new Rect(body.x, y, body.width, PanelHeight(m)), property, m);
					DrawInfo(property, position);
					DrawCompletion(property, position);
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

		/// <summary>An Enter just put a completion in: its character half must not add a line break.</summary>
		static bool _eatNewline;

		/// <summary>Set while a GUI pass ends early because of an undo or redo made in it.</summary>
		static bool _undoExit;

		/// <summary>
		/// The header's tooltip: the language, a blank line, then one line per signature row as the code
		/// writes it ("in float attack", "out Vector3 point"), with the C# tuple name when there is one.
		/// </summary>
		static string HeaderTip(Model m, string lang)
		{
			List<string> rows = new();
			void Rows(string side, TinyType[] ts, string[] names)
			{
				for (int i = 0; ts != null && i < ts.Length; i++)
				{
					string name = names != null && i < names.Length ? names[i] : null;
					rows.Add(side + " " + (ts[i]?.name ?? "?") + (string.IsNullOrEmpty(name) ? "" : " " + name));
				}
			}
			Rows("in", m.inTypes, m.inNames);
			Rows("out", m.outTypes, m.outNames);
			return rows.Count == 0 ? lang : lang + "\n\n" + string.Join("\n", rows);
		}

		/// <summary>
		/// The header's short signature: "float → Vector3", a side with several values "(...)", with none "void".
		/// Null when both sides have none. An observable or event has no inputs: only its output, null for none.
		/// </summary>
		static string ShortSignature(Model m)
		{
			string Side(TinyType[] ts) => ts == null ? "?" : ts.Length == 0 ? "void" : ts.Length > 1 ? "(...)" : ts[0]?.name ?? "?";
			ScriptKind kind = m.field.Script.Kind;
			if (kind == ScriptKind.Observable || kind == ScriptKind.Event)
				return m.outTypes != null && m.outTypes.Length == 0 ? null : Side(m.outTypes);
			if (m.inTypes != null && m.outTypes != null && m.inTypes.Length == 0 && m.outTypes.Length == 0) return null;
			return Side(m.inTypes) + " → " + Side(m.outTypes);
		}

		/// <summary>The header line: the language, the kind and the short signature ("UniLang · Method · float → Vector3"), then the state icon.</summary>
		/// <remarks>
		/// The state: ❌ with errors; a plain ✓ when it compiles and no run goes; while a run is paused
		/// (or has a pointer set by hand) a yellow, while it runs a blue, play button at the end.
		/// </remarks>
		void DrawSummary(Rect headerRect, Model m)
		{
			bool active = !m.HasErrors && (m.Paused || m.Running);
			string glyph = m.HasErrors ? " · ❌" : active ? "" : " · ✓";

			string lang;
			try { lang = m.field.Script.Language.DisplayName; }
			catch (Exception) { lang = m.field.Script.LanguageType.Name; }

			string signature = ShortSignature(m);
			string text = lang + " · " + m.field.Script.Kind +
			              (signature != null ? " · " + signature : "") + glyph;

			float x = headerRect.x + EditorGUIUtility.labelWidth;
			float right = headerRect.xMax;
			ScriptKind kind = m.field.Script.Kind;
			if (kind == ScriptKind.Observable || kind == ScriptKind.Event)
				right = DrawListeners(headerRect, right, m.field.Script);
			if (active)
			{
				// The Control row's Play button in small: the state colour with the play icon, and the main
				// code's 'prog' after it as text once it is above 0%.
				int percent = m.script?.script != null && m.script.script.usesProgress
					? Mathf.FloorToInt(Mathf.Clamp01(float.IsNaN(m.run.Progress) ? 0 : m.run.Progress) * 100 + 1e-4f)
					: 0;
				GUIContent percentText = new(percent > 0 ? percent + "%" : "");
				float textWidth = percent > 0 ? HeaderPercent.CalcSize(percentText).x : 0;
				float h = Mathf.Round(headerRect.height - 2), s = Mathf.Min(16, h - 2);
				float w = percent > 0 ? Mathf.Round(4 + s + 2 + textWidth + 5) : h + 6;
				Rect mark = new(Mathf.Round(right - w), Mathf.Round(headerRect.y + (headerRect.height - h) / 2), w,
					h);
				if (Event.current.type == EventType.Repaint)
				{
					GUI.DrawTexture(mark, Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0,
						m.Paused ? CommandPaused : CommandOn, 0, _commandRadius);
					Texture icon = Icon("PlayButton", null).image;
					float iconX = percent > 0 ? mark.x + 4 : mark.x + (w - s) / 2;
					if (icon != null)
						GUI.DrawTexture(new Rect(iconX, mark.y + (h - s) / 2, s, s), icon, ScaleMode.ScaleToFit);
					if (percent > 0)
						HeaderPercent.Draw(new Rect(iconX + s + 2, mark.y, textWidth, h), percentText, false, false, false,
							false);
				}

				GUI.Label(mark,
					new GUIContent("",
						(m.Paused ? "Paused" : "Running") + (percent > 0 ? ", prog " + percent + "%" : "")));
				right = mark.x - 4;
			}

			GUI.Label(new Rect(x, headerRect.y, Mathf.Max(0, right - x), headerRect.height),
				new GUIContent(text, HeaderTip(m, lang)), CodeStyles.Summary);
		}

		/// <summary>
		/// An Observable's or Event's eye and listener count at the header's right end, an Event that isn't
		/// broadcasting dimmed with "Not broadcasting" before it; returns the x left of it.
		/// </summary>
		static float DrawListeners(Rect headerRect, float right, TinyScript script)
		{
			int count = script.ListenerCount;
			bool off = script is IBroadcaster { IsBroadcasting: false };
			string listeners = count + (count == 1 ? " listener" : " listeners");
			string tip = script.Kind == ScriptKind.Observable
				? "Observable · " + listeners + ".\nRuns again when a link changes while it has a listener."
				: "Event · " + (off ? "Not broadcasting" : "Broadcasting") + " · " + listeners +
				  ".\nStartBroadcast() in C# starts it, and its main code starts over after each full pass; StopBroadcast() lets the pass finish, Stop() ends it at once.\nListeners start nothing: the code reads their count as 'subscribers' (wait until subscribers > 0).";
			GUIContent text = new(off ? "Not broadcasting  " + count : count.ToString());
			float s = 14, textWidth = CodeStyles.Summary.CalcSize(text).x;
			Rect r = new(Mathf.Round(right - s - 2 - textWidth - 2), headerRect.y, s + 2 + textWidth, headerRect.height);
			Color color = GUI.color;
			if (off) GUI.color = new Color(color.r, color.g, color.b, color.a * 0.5f);
			float textX = r.x;
			if (off)
			{
				GUIContent label = new("Not broadcasting  ");
				float w = CodeStyles.Summary.CalcSize(label).x;
				GUI.Label(new Rect(r.x, r.y, w, r.height), label, CodeStyles.Summary);
				textX = r.x + w;
			}
			Texture eye = Icon("scenevis_visible_hover", null).image;
			if (eye != null)
				GUI.DrawTexture(new Rect(textX, Mathf.Round(r.y + (r.height - s) / 2), s, s), eye, ScaleMode.ScaleToFit);
			GUIContent number = new(count.ToString());
			GUI.Label(new Rect(textX + s + 2, r.y, CodeStyles.Summary.CalcSize(number).x, r.height), number, CodeStyles.Summary);
			GUI.color = color;
			GUI.Label(r, new GUIContent("", tip));
			return r.x - 4;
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
					_headerPercent = new GUIStyle(CommandContent) { alignment = TextAnchor.MiddleLeft, fontSize = 11 };
				}

				return _headerPercent;
			}
		}

		// ---- Controls -------------------------------------------------------------------------

		// One joined group of narrow buttons: Play / Pause (one button: Play from the pointer, or from
		// the top when there is none; Pause while it goes), Step, Stop (ends the run and clears the
		// pointers, the values stay), Reset (the values back to default too). Then, apart, Word wrap.
		const float _commandWidth = 30;

		void DrawControls(Rect r, SerializedProperty property, Model m)
		{
			bool compiled = m.script != null;
			bool running = m.Running;
			bool coroutine = m.field.Script.Kind.RunsOverTime();
			// Whole pixels, so the 1 px gaps between the joined buttons all look the same.
			float y = Mathf.Round(r.y), h = Mathf.Round(r.height), x = Mathf.Round(r.x);
			const float groupWidth = 4 * _commandWidth, gap = 6;

			// Left: the layout: the code only, the state (the variables table), or both (one setting for every field).
			CodeView view = CodeStyles.View;
			(CodeView view, CommandStyle side, string text, string hint)[] views =
			{
				(CodeView.Code, CommandStyle.Left, "Code", "Code only"),
				(CodeView.Variables, CommandStyle.Mid, "State", "Variables and values"),
				(CodeView.Split, CommandStyle.Right, "Both", "Code, Variables and values"),
			};
			foreach ((CodeView v, CommandStyle side, string text, string hint) in views)
			{
				if (Command(new Rect(x, y, _viewWidth, h), side, new GUIContent(text, hint), true, false, toggled: view == v) && view != v)
				{
					CodeStyles.View = v;
					UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
				}

				x += _viewWidth;
			}

			// Middle: the run controls, centred while there is room.
			x = Mathf.Round(Mathf.Max(x + gap, r.center.x - groupWidth / 2));
			if (running)
			{
				// Running: the pause icon on blue.
				if (Command(new Rect(x, y, _commandWidth, h), CommandStyle.Left, "PauseButton", "Pause run", true, true))
					m.run.Pause();
			}
			// Paused (or a pointer set by hand): the play arrow on yellow; clicking plays on from the pointer.
			// An Event's play is StartBroadcast, as from C#; runs over time are tied to the field's object like Run(…, this).
			IBroadcaster broadcaster = m.field.Script as IBroadcaster;
			Object owner = property.serializedObject.targetObject;
			if (!running && Command(new Rect(x, y, _commandWidth, h), CommandStyle.Left, "PlayButton",
				    m.Paused ? "Continue run" : broadcaster != null ? "Start broadcasting" : "Run the script", compiled, m.Paused, true))
				Act(property, m, run =>
				{
					// A run with a pointer (paused, or set by hand) plays on from it; otherwise it starts from the top.
					if (broadcaster != null && run.Status != ExecutionStatus.Running) broadcaster.StartBroadcast(true);
					else
					{
						run.Resume();
						broadcaster?.StartBroadcast(true);
					}
					if (!coroutine) run.RunToEnd();
					else
					{
						m.field.Track(owner);
						run.Advance();
					}
				});

			x += _commandWidth;

			if (Command(new Rect(x, y, _commandWidth, h), CommandStyle.Mid, "StepButton",
				    "Run only the next statement and pause", compiled, false))
				Act(property, m, run =>
				{
					if (run.Status != ExecutionStatus.Running)
					{
						run.StartDebug();
						run.Pause();
						if (coroutine) m.field.Track(owner);
						return;
					}

					run.Pause();
					run.Step();
				});
			x += _commandWidth;

			if (Command(new Rect(x, y, _commandWidth, h), CommandStyle.Mid, "StopButton",
				    "Stop run, reset pointers", true, false))
				(m.run != null && m.Active ? m.run : m.broken)?.Stop();
			x += _commandWidth;

			if (Command(new Rect(x, y, _commandWidth, h), CommandStyle.Right,
				    new GUIContent("↺", "Reset default values"), true,
				    false))
			{
				m.field.Script.Reset();
				GUI.changed = true;
			}

			// Right: the toggles, then apart the settings.
			x = Mathf.Round(Mathf.Max(x + _commandWidth + gap, r.xMax - 5 * _toggleWidth - _settingsGap));
			bool wrap = CodeStyles.WordWrap;
			if (Command(new Rect(x, y, _toggleWidth, h), CommandStyle.Left,
				    new GUIContent("↩", "Word wrap: " + (wrap ? "On" : "Off")), true, false, toggled: wrap))
			{
				CodeStyles.WordWrap = !wrap;
				UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
			}

			x += _toggleWidth;

			bool follow = CodeStyles.FollowPointer;
			if (Command(new Rect(x, y, _toggleWidth, h), CommandStyle.Mid,
				    new GUIContent("↕", "Follow pointer: " + (follow ? "On" : "Off") +
				                       "\nDuring a debug run of a method and any run of a coroutine, the code scrolls to the pointer when it moves out of view"),
				    true, false, toggled: follow))
				CodeStyles.FollowPointer = !follow;
			x += _toggleWidth;

			// Keeping play mode edits: only for fields on MonoBehaviours (scene objects); one setting for every field.
			bool keep = CodeStyles.KeepPlayModeEdits;
			bool onBehaviour = property.serializedObject.targetObject is MonoBehaviour;
			if (Command(new Rect(x, y, _toggleWidth, h), CommandStyle.Mid,
				    KeepIcon("Keep play mode edits: " + (keep ? "On" : "Off") +
				             (onBehaviour ? "\nThe code and link objects changed in play mode are written back when it ends"
					             : "\nOnly for fields on MonoBehaviours")), onBehaviour, false, toggled: keep && onBehaviour))
				CodeStyles.KeepPlayModeEdits = !keep;
			x += _toggleWidth;

			State state = StateOf(property);
			if (Command(new Rect(x, y, _toggleWidth, h), CommandStyle.Right,
				    SearchIcon("Search: " + (state.findOpen ? "On" : "Off") + (TinyShortcuts.Text(TinyCommand.Find) is { Length: > 0 } keys ? "\n" + keys : "")), true, false,
				    toggled: state.findOpen))
			{
				if (state.findOpen) CloseFind(state, property, false);
				else RunCommand(TinyCommand.Find, property, m, state, CodeStyles.View != CodeView.Variables);
			}
			x += _toggleWidth + _settingsGap;

			if (Command(new Rect(x, y, _toggleWidth, h), CommandStyle.Single, SettingsIcon("Preferences > TinyLang"), true, false))
				SettingsService.OpenUserPreferences(TinyLangSettings.Path);
		}

		enum CommandStyle { Left, Mid, Right, Single }

		const float _viewWidth = 42;

		// The find bar's state shared by every field (see State.findOpen); not saved.
		static bool _findOpen, _replaceOpen, _matchCase, _wholeWord;
		const float _toggleWidth = 26;
		const float _settingsGap = 3;

		/// <summary>The keep-play-mode-edits button: Unity's save icon, or a glyph when the icon is missing.</summary>
		static GUIContent KeepIcon(string tooltip)
		{
			GUIContent icon = Icon("SaveAs", tooltip);
			return icon.image != null ? icon : new GUIContent("⤓", tooltip);
		}

		static GUIContent SearchIcon(string tooltip)
		{
			GUIContent icon = Icon("Search Icon", tooltip);
			return icon.image != null ? icon : new GUIContent("⌕", tooltip);
		}

		static GUIContent SettingsIcon(string tooltip)
		{
			GUIContent icon = Icon("_Popup", tooltip);
			return icon.image != null ? icon : new GUIContent("⚙", tooltip);
		}

		// The colors of Unity's main toolbar Play / Pause / Step buttons. The built-in AppCommand
		// styles draw darker in the Inspector than on the toolbar, so the buttons are drawn here.
		static Color CommandNormal =>
			EditorGUIUtility.isProSkin ? new Color32(80, 80, 80, 255) : new Color32(228, 228, 228, 255);

		static Color CommandHover =>
			EditorGUIUtility.isProSkin ? new Color32(90, 90, 90, 255) : new Color32(236, 236, 236, 255);

		static Color CommandDisabled =>
			EditorGUIUtility.isProSkin ? new Color32(58, 58, 58, 255) : new Color32(210, 210, 210, 255);

		static Color CommandPressed =>
			EditorGUIUtility.isProSkin ? new Color32(66, 66, 66, 255) : new Color32(200, 200, 200, 255);

		static Color CommandOn =>
			EditorGUIUtility.isProSkin ? new Color32(70, 96, 124, 255) : new Color32(150, 195, 251, 255);

		static Color CommandOnHover => EditorGUIUtility.isProSkin
			? new Color32(82, 110, 140, 255)
			: new Color32(166, 206, 255, 255);

		static Color CommandOnPressed =>
			EditorGUIUtility.isProSkin ? new Color32(58, 80, 104, 255) : new Color32(124, 172, 232, 255);

		// The paused (yellow) "on" look of the Play button.
		static Color CommandPaused => EditorGUIUtility.isProSkin
			? new Color32(124, 106, 40, 255)
			: new Color32(250, 222, 120, 255);

		static Color CommandPausedHover => EditorGUIUtility.isProSkin
			? new Color32(138, 119, 50, 255)
			: new Color32(255, 230, 145, 255);

		static Color CommandPausedPressed =>
			EditorGUIUtility.isProSkin ? new Color32(106, 90, 32, 255) : new Color32(232, 202, 98, 255);

		const float _commandRadius = 3;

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
					_commandContent = new GUIStyle(EditorStyles.label)
						{ alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0), fontSize = 13 };
					_commandContent.normal.textColor = _commandContent.hover.textColor =
						_commandContent.active.textColor = EditorGUIUtility.isProSkin
							? new Color32(196, 196, 196, 255)
							: new Color32(60, 60, 60, 255);
				}

				return _commandContent;
			}
		}

		static readonly Dictionary<string, GUIContent> _icons = new();

		/// <summary>A built-in editor icon ("PlayButton"; "PlayButton On" for the pressed look), with the tooltip.</summary>
		static GUIContent Icon(string name, string tooltip)
		{
			if (!_icons.TryGetValue(name, out GUIContent icon))
			{
				Texture image = EditorGUIUtility.IconContent(name).image;
				_icons[name] = icon = new GUIContent(image);
			}

			return new GUIContent(icon.image, tooltip);
		}

		/// <summary>
		/// One button of the group, with a built-in editor icon; <paramref name="on"/> draws it pressed, in
		/// blue (running) or, with <paramref name="paused"/>, yellow. Returns true when clicked.
		/// </summary>
		static bool Command(Rect r, CommandStyle side, string icon, string tooltip, bool enabled, bool on,
			bool paused = false) =>
			// Only the color shows "on": Unity's "PlayButton On" icon is a stop square, so the plain icon is kept.
			Command(r, side, Icon(icon, tooltip), enabled, on, paused);

		// The button under a mouse press (drawn darker until the mouse is released).
		static Rect _pressedCommand;
		static bool _commandPressed;

		static bool Command(
			Rect r,
			CommandStyle side,
			GUIContent content, 
			bool enabled, 
			bool on,
			bool paused = false,
			bool toggled = false)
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
				Rect body = side is CommandStyle.Left or CommandStyle.Mid
					? new Rect(r.x, r.y, r.width - 1, r.height)
					: r;
				float left = side is CommandStyle.Left or CommandStyle.Single ? _commandRadius : 0;
				float right = side is CommandStyle.Right or CommandStyle.Single ? _commandRadius : 0;
				Color color = on && paused
					? (pressed ? CommandPausedPressed : hover ? CommandPausedHover : CommandPaused)
					: on || toggled // a toggle that is on is blue, like a running command
						? (pressed ? CommandOnPressed : hover ? CommandOnHover : CommandOn)
						: !enabled
							? CommandDisabled
							: pressed
								? CommandPressed
								: hover
									? CommandHover
									: CommandNormal;
				GUI.DrawTexture(body, Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0, color, Vector4.zero,
					new Vector4(left, right, right, left));
			}

			using (new EditorGUI.DisabledScope(!enabled))
				return GUI.Button(r, content, CommandContent) && enabled;
		}

		void Act(SerializedProperty property, Model m, Action<Execution> action)
		{
			property.serializedObject.ApplyModifiedProperties();
			CompiledScript script = m.field.Script.GetCompiled();
			if (script == null) return;
			Execution run = m.field.Script.GetExecution(script);
			action(run);
			GUI.changed = true;
		}

		// ---- The box: the code -----------------------------------------------------------------

		void DrawBox(Rect box, SerializedProperty property, Model m)
		{
			CodeView view = CodeStyles.View;
			// Code only: no value column, the code takes its place.
			float valueWidth = view == CodeView.Code ? 0 : ValueWidth(box.width, LeftWidth(m.codeLineCount));
			// The dark code background ends just before the value column: the values sit outside it.
			float codeWidth = box.width - _barSpace - valueWidth - (view == CodeView.Code ? 0 : _codeGap);
			float y = box.y + _pad;
			float codeHeight = VisibleLines(m) * CodeLine;
			// It takes the whole box height (the corner grip sits in its bottom-right corner).
			EditorGUI.DrawRect(new Rect(box.x, box.y, Mathf.Max(0, codeWidth), box.height), CodeStyles.BoxBackground);
			// The value column has the same background, from just after the code to the box's scrollbar.
			float valueX = Mathf.Max(0, codeWidth) + 2;
			EditorGUI.DrawRect(
				new Rect(box.x + valueX, box.y, Mathf.Max(0, box.width - _barSpace - valueX), box.height),
				CodeStyles.ValueBackground);
			// One resize handle, in the code box's bottom-right corner: sideways the value column's width,
			// up and down the number of lines shown. Handled before the code, so the text area under it
			// never takes the click.
			DrawCornerGrip(
				new Rect(box.x + codeWidth - _cornerGripSize - 2, box.yMax - _cornerGripSize - 2, _cornerGripSize + 2,
					_cornerGripSize + 2),
				box.width, LeftWidth(m.codeLineCount), valueWidth, property, m);
			if (view == CodeView.Variables)
			{
				DrawVariables(new Rect(box.x, y, box.width, codeHeight), valueWidth, property, m);
				return;
			}

			DrawCode(new Rect(box.x, y, box.width, codeHeight), valueWidth, property, m);
			y += codeHeight;
			State state = StateOf(property);
			if (state.hScrollShown)
			{
				// Under the code column only, from the code's left edge, leaving room for the corner grip.
				float left = LeftWidth(m.codeLineCount);
				Rect bar = new(box.x + left, y + 2, Mathf.Max(0, codeWidth - left - _cornerGripSize - 2),
					_hScrollHeight - 2);
				state.hScroll = GUI.HorizontalScrollbar(bar, state.hScroll, state.hScrollView, 0, state.hScrollContent);
			}
		}

		/// <summary>Touching the code pauses the run (spec 5.3); it follows the edit once the code compiles.</summary>
		void ApplyAndStop(SerializedProperty property, Model m)
		{
			property.serializedObject.ApplyModifiedProperties();
			if (m.Active) m.run.Pause();
			m.broken?.Pause();
		}

		// ---- Value column width ------------------------------------------------------------------
		// Dragged with the corner grip; one width for every field, kept in EditorPrefs, one for the State view and
		// one for Both. Until it is dragged, the column takes about a third of the box.

		const float _minValueWidth = 40;
		static readonly Dictionary<CodeView, float> _valueWidths = new();

		static string ValueWidthPref(CodeView view) => view == CodeView.Variables ? "TinyLang.StateValueColumnWidth" : "TinyLang.ValueColumnWidth";

		static float SavedValueWidth(CodeView view)
		{
			if (!_valueWidths.TryGetValue(view, out float width))
				_valueWidths[view] = width = EditorPrefs.GetFloat(ValueWidthPref(view), -1);
			return width;
		}

		static float MaxValueWidth(float width, float leftWidth) => Mathf.Max(_minValueWidth, width - leftWidth - 80);

		static float ValueWidth(float boxWidth, float leftWidth)
		{
			float saved = SavedValueWidth(CodeStyles.View);
			return saved > 0
				? Mathf.Clamp(saved, _minValueWidth, MaxValueWidth(boxWidth, leftWidth))
				: Mathf.Clamp(boxWidth * 0.36f, 80, 260);
		}

		/// <summary>The gap between the code box and the value column.</summary>
		const float _codeGap = 6;

		const float _cornerGripSize = 10;
		static readonly int _cornerGripHint = "TinyCornerGrip".GetHashCode();

		/// <summary>
		/// The code box's resize handle: dragging it sideways changes the value column's width (kept in
		/// EditorPrefs, one width for the State view and one for Both), up and down the number of lines shown (snapping to whole lines).
		/// </summary>
		void DrawCornerGrip(Rect r, float boxWidth, float leftWidth, float valueWidth, SerializedProperty property,
			Model m)
		{
			State state = StateOf(property);
			// The drag is kept in the field's state, not just in hotControl: the control id would follow the
			// number of controls drawn before it, which changes from event to event.
			int id = GUIUtility.GetControlID(_cornerGripHint, FocusType.Passive);
			if (state.gripDragging && GUIUtility.hotControl != id) GUIUtility.hotControl = id;
			EditorGUIUtility.AddCursorRect(state.gripDragging ? new Rect(-10000, -10000, 20000, 20000) : r,
				CodeStyles.View == CodeView.Code ? MouseCursor.ResizeVertical : MouseCursor.ResizeUpLeft);
			Event e = Event.current;
			switch (e.rawType)
			{
				case EventType.Repaint:
				{
					// Three diagonal strokes of dots, like a window's resize corner.
					Color c = state.gripDragging || r.Contains(e.mousePosition)
						? (EditorGUIUtility.isProSkin ? Color.white : Color.black)
						: CodeStyles.Muted;
					for (int i = 0; i < 3; i++)
					for (int j = 0; j <= i; j++)
						EditorGUI.DrawRect(new Rect(r.xMax - 3 - 3 * (i - j), r.yMax - 3 - 3 * j, 2, 2), c);
					break;
				}
				case EventType.MouseDown when e.button == 0 && r.Contains(e.mousePosition):
					GUIUtility.hotControl = id;
					GUIUtility.keyboardControl = 0;
					state.gripDragging = true;
					state.dragStart = e.mousePosition;
					state.dragStartLines = VisibleLines(m);
					state.dragStartValueWidth = valueWidth;
					e.Use();
					break;
				case EventType.MouseDrag when state.gripDragging:
				{
					Vector2 d = e.mousePosition - state.dragStart;
					if (CodeStyles.View != CodeView.Code)
						_valueWidths[CodeStyles.View] = Mathf.Clamp(state.dragStartValueWidth - d.x, _minValueWidth,
							MaxValueWidth(boxWidth, leftWidth));
					int lines = Mathf.Clamp(state.dragStartLines + Mathf.RoundToInt(d.y / CodeLine), _minLines,
						_maxLines);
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
				case EventType.MouseUp when state.gripDragging:
					state.gripDragging = false;
					GUIUtility.hotControl = 0;
					if (CodeStyles.View != CodeView.Code && SavedValueWidth(CodeStyles.View) > 0)
						EditorPrefs.SetFloat(ValueWidthPref(CodeStyles.View), SavedValueWidth(CodeStyles.View));
					e.Use();
					break;
			}
		}

		void DrawCode(Rect area, float valueWidth, SerializedProperty property, Model m)
		{
			State state = StateOf(property);
			// Ctrl (Cmd) + mouse wheel over the code box changes the font size (the Preferences > TinyLang setting).
			Event wheel = Event.current;
			if (wheel.type == EventType.ScrollWheel && (wheel.control || wheel.command) &&
			    area.Contains(wheel.mousePosition))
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
			else if (wheel.type == EventType.ScrollWheel && state.hScrollShown && area.Contains(wheel.mousePosition) &&
			         (wheel.shift || Mathf.Abs(wheel.delta.x) > Mathf.Abs(wheel.delta.y)))
			{
				float d = wheel.shift && wheel.delta.x == 0 ? wheel.delta.y : wheel.delta.x;
				state.hScroll = Mathf.Clamp(state.hScroll + d * 12, 0,
					Mathf.Max(0, state.hScrollContent - state.hScrollView));
				wheel.Use();
			}

			float lineH = CodeLine;
			int visible = VisibleLines(m);
			bool wrap = CodeStyles.WordWrap;
			// Word wrap is done by the code box itself (see TinyUnityScriptDrawer.Wrap), never by the text engine.
			GUIStyle textStyle = CodeStyles.CodeText(false), inputStyle = CodeStyles.CodeEdit(false);
			RowMap rows = RowsOf(state, m);
			float contentHeight = Mathf.Max(rows.Total, visible) * lineH;
			// The scroll bar, with the marks in it, takes the right edge (see DrawScrollBar).
			float innerWidth = area.width - _barSpace;
			float maxScroll = Mathf.Max(0, contentHeight - area.height);

			// The code scrolls by whole rows: the wheel moves a row per notch step (at least one), and the
			// scrollbar's value is snapped, so no half row shows at the top or bottom.
			if (wheel.type == EventType.ScrollWheel && wheel.delta.y != 0 && maxScroll > 0 &&
			    area.Contains(wheel.mousePosition))
			{
				int step = Mathf.RoundToInt(wheel.delta.y);
				if (step == 0) step = wheel.delta.y > 0 ? 1 : -1;
				state.scroll.y = Mathf.Clamp(state.scroll.y + step * lineH, 0, maxScroll);
				wheel.Use();
			}

			// Following the run: when the main pointer moves to a line out of view, that line is centered. Only
			// when the run moves it, so scrolling away by hand stays until the next step, and editing the code
			// (a new compiled script, or none while it doesn't compile) never scrolls.
			if (CodeStyles.FollowPointer && m.Active && (m.run.IsDebug || m.field.Script.Kind.RunsOverTime()))
			{
				int line = m.run.CurrentStatement != null ? m.run.CurrentStatement.span.Line : -1;
				bool moved = line != state.followLine && m.script == state.followScript;
				state.followLine = line;
				state.followScript = m.script;
				float top = rows.Top(line), bottom = rows.Top(line + 1);
				if (moved && line > 0 && (top < state.scroll.y || bottom > state.scroll.y + area.height))
					state.scroll.y = Mathf.Clamp(Mathf.Round((top - (area.height - (bottom - top)) / 2) / lineH) * lineH, 0, maxScroll);
			}

			// No scrollbars of its own: the custom bar beside it scrolls it.
			state.scroll = GUI.BeginScrollView(area, state.scroll, new Rect(0, 0, innerWidth, contentHeight), false, false,
				GUIStyle.none, GUIStyle.none);
			state.scroll.y = Mathf.Min(Mathf.Round(state.scroll.y / lineH) * lineH, maxScroll);
			try
			{
				float numberWidth = NumberWidth(m.codeLineCount);
				float leftWidth = _breakWidth + _pointerWidth + numberWidth;
				Rect textRect = new(leftWidth, 0, Mathf.Max(40, innerWidth - leftWidth - valueWidth - _codeGap),
					contentHeight);

				// Lines longer than the code column: a horizontal scrollbar under the box (see DrawBox), or with
				// word wrap, more rows for them.
				float textWidth = wrap ? 0 : LongestLineWidth(m.display) + 8;
				// Decided only when the Inspector repaints: in the Layout event the rect is a placeholder (often
				// 1 px wide), and Unity also runs OnGUI outside the view to find tooltips, with another width.
				// Deciding in those passes made the box jump a line every frame. Once shown, the bar stays until
				// the code is clearly narrower, so a width at the edge doesn't flip it either.
				if (Event.current.type == EventType.Repaint && InEditorView)
				{
					int columns = wrap ? WrapColumns(textRect.width, inputStyle) : 0;
					if (columns != state.wrapColumns)
					{
						state.wrapColumns = columns;
						RepaintView();
					}

					if (wrap && (state.rows == null || state.rowsText != m.display ||
					             state.rowsWidth != textRect.width || state.rowsFont != CodeStyles.FontSize))
					{
						RowMap measured = MeasureRows(m.display, m.codeLineCount, textRect.width, inputStyle);
						bool moved = state.rows == null || !state.rows.start.SequenceEqual(measured.start);
						state.rows = measured;
						state.rowsText = m.display;
						state.rowsWidth = textRect.width;
						state.rowsFont = CodeStyles.FontSize;
						if (moved) RepaintView();
					}

					bool wide = state.hScrollShown ? textWidth > textRect.width - 16 : textWidth > textRect.width;
					if (wide != state.hScrollShown)
					{
						state.hScrollShown = wide; // the box's height changes with it
						RepaintView();
					}

					state.hScrollView = textRect.width;
					state.hScrollContent = Mathf.Max(textWidth, textRect.width);
					state.hScroll = wide ? Mathf.Clamp(state.hScroll, 0, state.hScrollContent - state.hScrollView) : 0;
				}

				// The code inside its clip group: shifted left by the horizontal scroll.
				Rect codeRect = new(-state.hScroll, 0, state.hScrollContent, contentHeight);
				HashSet<int> pointerLines = PointerLines(m, out HashSet<int> forkLines);

				// The lines in view, 0-based: first up to (not with) last.
				int firstRow = Mathf.Max(0, Mathf.FloorToInt(state.scroll.y / lineH));
				int first = rows.LineAtRow(firstRow) - 1;
				int last = Mathf.Min(m.codeLineCount, rows.LineAtRow(firstRow + visible) + 1);
				// The numbers are one label in the code's own font and layout, so they line up with the code
				// on every line, whatever the font's metrics. A wrapped line's extra rows have no number.
				if (Event.current.type == EventType.Repaint)
					CodeStyles.Gutter.Draw(new Rect(_breakWidth + _pointerWidth, 0, numberWidth, contentHeight),
						new GUIContent(LineNumbers(rows)), false, false, false, false);
				// While paused, or with no run, the main pointer can be dragged (or clicked) to another
				// statement (spec 5.3); with no run this sets a pointer, and Play goes on from it.
				bool movable = m.script != null && (m.Paused || !m.Active) && m.broken == null;
				Rect gutterRect = new(_breakWidth, 0, _pointerWidth + numberWidth, contentHeight);
				// Like the breakpoints: the mouse over a line the pointer can go to shows a dimmed ▶,
				// over a pointer a white one.
				int pointerHover = 0;
				if (movable)
				{
					int over = TrackHoverLine(gutterRect,
						new Rect(gutterRect.x, state.scroll.y, gutterRect.width, area.height),
						state, rows, ref state.pointerHover);
					if (over > 0 && Event.current.type == EventType.Repaint && !pointerLines.Contains(over) &&
					    (m.run != null ? m.run.StatementAtLine(over) : Execution.MainStatementAtLine(m.script, over)) ==
					    null)
						over = 0; // no statement the pointer can go to
					pointerHover = over;
				}
				else state.pointerHover = 0;

				if (Event.current.type == EventType.Repaint)
				{
					GUIStyle p = GutterMark();
					for (int i = first; i < last; i++)
					{
						Rect g = new(_breakWidth, rows.Top(i + 1) + _rowNudge, _pointerWidth, lineH);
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
				DrawBreakpoints(new Rect(0, 0, _breakWidth, contentHeight), new Rect(0, state.scroll.y, _breakWidth, area.height),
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
				GUI.BeginGroup(new Rect(textRect.x, 0, textRect.width, contentHeight));
				try
				{
					// Highlighted text behind, the real (invisible-text) TextArea on top.
					LanguageSchema schema = null;
					try { schema = m.field.Script.Language.Schema; }
					catch (Exception) { }

					Rect codeView = new(0, state.scroll.y, textRect.width, area.height);
					if (Event.current.type == EventType.Repaint)
					{
						DrawFindMatches(codeRect, codeView, state, m, rows, inputStyle);
						DrawOccurrences(codeRect, codeView, state, m, rows, inputStyle);
						if (CodeStyles.IndentGuides) DrawIndentGuides(codeRect, codeView, m, rows, inputStyle);
					}

					if (Event.current.type == EventType.Repaint)
						textStyle.Draw(codeRect, new GUIContent(ToDisplayRich(CodeStyles.Highlight(m.code, schema), m.code)), false,
							false, false, false);

					// The TextArea edits the display text, where a tab is a pair of no-break spaces (so it is
					// drawn two characters wide); FromDisplay turns each pair back into a real tab.
					string controlName = "TinyCode_" + FieldKey(property);
					string code = m.display;
					bool changed = false;
					Event e = Event.current;
					bool focusedHere = GUI.GetNameOfFocusedControl() == controlName;
					FollowWrap(m, focusedHere);
					SymbolsBeforeText(property, m, state, codeRect, codeView, inputStyle, controlName);
					CompletionBeforeText(property, m, state, focusedHere);
					if (focusedHere && TinyShortcuts.Match(e, out TinyCommand? command))
					{
						e.Use();
						if (command is TinyCommand c) RunCommand(c, property, m, state, true);
					}

					// Enter with the completion list open puts the picked name in, like Tab; its character half is eaten.
					bool accept = e.type == EventType.KeyDown && focusedHere && e.keyCode is KeyCode.Return or KeyCode.KeypadEnter &&
					              CompletionOf(property).open && CompletionOf(property).shown.Count > 0;
					if (e.type == EventType.KeyDown && focusedHere && _eatNewline && e.keyCode == KeyCode.None &&
					    e.character is '\n' or '\r')
					{
						_eatNewline = false;
						e.Use();
					}

					// Copy and Cut give the code: real tabs, no soft breaks of word wrap.
					if (e.type == EventType.KeyDown && focusedHere && EditorGUI.actionKey && e.keyCode is KeyCode.C or KeyCode.X &&
					    FocusedTextEditor() is TextEditor clip && clip.hasSelection)
					{
						EditorGUIUtility.systemCopyBuffer = FromDisplay(clip.SelectedText);
						if (e.keyCode == KeyCode.X)
						{
							clip.DeleteSelection();
							code = clip.text;
							changed = true;
						}

						e.Use();
					}

					if (e.type == EventType.KeyDown && focusedHere &&
					    (e.keyCode == KeyCode.Tab || e.character == '\t' || e.keyCode == KeyCode.Backspace ||
					     e.keyCode == KeyCode.Delete || accept))
					{
						bool handled = e.keyCode == KeyCode.Tab || e.character == '\t' || accept;
						if (GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl) is TextEditor te)
						{
							int caret = te.cursorIndex;
							string t = te.text;
							if (accept)
							{
								AcceptCompletion(property, m, te);
								_eatNewline = true;
								changed = true;
							}
							else if (e.keyCode == KeyCode.Tab)
							{
								// A selection over several lines indents them; otherwise the tab replaces the selection.
								if (!(te.hasSelection && IndentLines(property, m, state, te.cursorIndex, te.selectIndex)))
								{
									if (!AcceptCompletion(property, m, te)) te.ReplaceSelection(_displayTab);
									changed = true;
								}
							}
							// At a soft break of word wrap, Backspace and Delete remove the character beyond it.
							else if (!te.hasSelection && e.keyCode == KeyCode.Backspace &&
							         SoftBreakAt(t, caret, out int softStart, out int softEnd) && caret == softEnd && softStart > 0)
							{
								te.selectIndex = softStart - 1;
								te.DeleteSelection();
								changed = handled = true;
							}
							else if (!te.hasSelection && e.keyCode == KeyCode.Delete &&
							         SoftBreakAt(t, caret, out softStart, out softEnd) && caret == softStart && softEnd < t.Length)
							{
								te.selectIndex = softEnd + 1;
								te.DeleteSelection();
								changed = handled = true;
							}
							else if (!te.hasSelection && e.keyCode == KeyCode.Backspace && caret >= 2 &&
							         IsDisplayTabAt(t, caret - 2))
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
					    codeRect.Contains(e.mousePosition) && SelectTabRun(state, codeRect, code, e.mousePosition, inputStyle))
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

					if (focusedHere) FollowUndo(state, code);

					TextEditor kept = e.type == EventType.Used && focusedHere ? FocusedTextEditor() : null;
					int keepCursor = kept?.cursorIndex ?? 0, keepSelect = kept?.selectIndex ?? 0;
					GUI.SetNextControlName(controlName);
					EditorGUI.BeginChangeCheck();
					string edited = GUI.TextArea(codeRect, code, inputStyle);
					ApplyCaret(state, controlName, focusedHere, kept, keepCursor, keepSelect);

					if (EditorGUI.EndChangeCheck() || changed)
					{
						string now = changed ? code : edited;
						CompletionAfterEdit(property, m.display, now);
						bool joins = BeginCodeEdit(state, m.display, now);
						SerializedProperty codeProp = property.FindPropertyRelative("code");
						codeProp.stringValue = FromDisplay(now);
						ShiftBreakpoints(property, m.code, codeProp.stringValue);
						state.editedHere = true;
						ApplyAndStop(property, m);
						int after = FocusedTextEditor() is TextEditor te ? te.cursorIndex : state.cursor;
						EndCodeEdit(state, joins, after);
					}

					if (e.type == EventType.Repaint) TrackCaretName(state, m, focusedHere);
					// The current match scrolled into view (to the middle) when it changed.
					if (state.findReveal && e.type == EventType.Repaint)
					{
						state.findReveal = false;
						List<Occurrence> found = FindMatches(state, m);
						if (found.Count > 0)
						{
							GUIContent content = new(code);
							float y0 = inputStyle.GetCursorPixelPosition(codeRect, content, 0).y;
							float my = Mathf.Round(
								(inputStyle.GetCursorPixelPosition(codeRect, content, found[state.findCurrent].start)
									.y - y0) / lineH) * lineH;
							if (my < state.scroll.y || my + lineH > state.scroll.y + area.height)
							{
								state.scroll.y = Mathf.Clamp(Mathf.Round((my - area.height / 2) / lineH) * lineH, 0,
									Mathf.Max(0, contentHeight - area.height));
								RepaintView();
							}
						}
					}

					// Keep the caret in view sideways when it moves (typing at the end of a long line).
					if (focusedHere && state.hScrollShown && e.type == EventType.Repaint &&
					    FocusedTextEditor() is TextEditor caretEditor &&
					    caretEditor.cursorIndex != state.hScrollCaret)
					{
						state.hScrollCaret = caretEditor.cursorIndex;
						float cx = CodeStyles.CodeInput
							.GetCursorPixelPosition(codeRect, new GUIContent(code), caretEditor.cursorIndex).x;
						float target = state.hScroll;
						if (cx < 4) target += cx - 24;
						else if (cx > textRect.width - 8) target += cx - textRect.width + 24;
						target = Mathf.Clamp(target, 0, state.hScrollContent - state.hScrollView);
						if (!Mathf.Approximately(target, state.hScroll))
						{
							state.hScroll = target;
							RepaintView();
						}
					}

					// Keep the caret in view vertically when it moves or the text changes (a new line, arrows past
					// the edge). Only then: the wheel can still scroll the caret away.
					if (focusedHere && e.type == EventType.Repaint && FocusedTextEditor() is TextEditor rowEditor &&
					    (rowEditor.cursorIndex != state.vScrollCaret || code != state.vScrollText))
					{
						state.vScrollCaret = rowEditor.cursorIndex;
						state.vScrollText = code;
						// The caret's row, from its offset to the first caret position (as in MeasureRows): the
						// position alone is a row low.
						GUIContent content = new(code);
						float y0 = inputStyle.GetCursorPixelPosition(codeRect, content, 0).y;
						float cy = Mathf.Round(
							(inputStyle.GetCursorPixelPosition(codeRect, content, rowEditor.cursorIndex).y - y0) /
							lineH) * lineH;
						float target = state.scroll.y;
						if (cy < target) target = cy;
						else if (cy + lineH > target + area.height) target = cy + lineH - area.height;
						target = Mathf.Clamp(target, 0, Mathf.Max(0, contentHeight - area.height));
						if (!Mathf.Approximately(target, state.scroll.y))
						{
							state.scroll.y = target;
							RepaintView();
						}
					}

					if (e.type == EventType.Repaint) DrawCodeSquiggles(codeRect, m, inputStyle);
				}
				finally
				{
					GUI.EndGroup();
				}

				// Value column, one cell per declaration line (none in the code-only view).
				if (valueWidth > 0)
					DrawValueColumn(property, m, rows, innerWidth - valueWidth - 4, first, last, lineH, innerWidth);
			}
			finally
			{
				GUI.EndScrollView();
			}

			DrawScrollBar(FieldKey(property) + "/code", new Rect(area.x + innerWidth + _barGap, area.y, _barWidth, area.height), ref state.scroll.y, contentHeight,
				strip => DrawMarks(strip, contentHeight, state, m, rows));
		}

		/// <summary>The value cells beside the code: declarations, in / out rows and waits, on their lines. The fields reach the box's right edge.</summary>
		void DrawValueColumn(SerializedProperty property, Model m, RowMap rows, float cellX, int first, int last, float lineH, float innerWidth)
		{
			float cellWidth = innerWidth - cellX;
			// A field is one pixel taller than its line, so neighbours overlap by a pixel instead of leaving uneven gaps.
			foreach (KeyValuePair<int, VariableDeclaration> kv in m.declarationsByLine)
			{
				int line = kv.Key;
				if (line < 1 || line - 1 < first - 1 || line - 1 > last) continue;
				Rect cell = CellRect(cellX, cellWidth, rows.Top(line), lineH);
				VariableDeclaration d = kv.Value;
				if (d.symbol == null) continue;
				if (d.isRef) DrawRefCell(cell, property, m, d.symbol);
				else DrawValueCell(cell, m, d.symbol, d.initializer, d.symbol.type);
			}

			// The in / out rows: their values.
			foreach (KeyValuePair<int, HeaderRow> kv in m.rowsByLine)
			{
				int line = kv.Key;
				if (line < 1 || line - 1 < first - 1 || line - 1 > last ||
				    m.declarationsByLine.ContainsKey(line)) continue;
				Rect cell = CellRect(cellX, cellWidth, rows.Top(line), lineH);
				HeaderRow row = kv.Value;
				DrawValueCell(cell, m, row.symbol, row.@default ?? row.computed, row.symbol.type);
			}

			// The 'return value' lines: the output's value.
			foreach (KeyValuePair<int, ReturnStatement> kv in m.lines.returns)
			{
				int line = kv.Key;
				if (line < 1 || line - 1 < first - 1 || line - 1 > last || kv.Value.output == null ||
				    m.declarationsByLine.ContainsKey(line) || m.rowsByLine.ContainsKey(line)) continue;
				DrawValueCell(CellRect(cellX, cellWidth, rows.Top(line), lineH), m, kv.Value.output, kv.Value.value, kv.Value.output.type);
			}

			// Every flow's current wait (the main code's and each running task's) shows its progress on its own line.
			if (m.Active)
			{
				List<TinyWait> waits = new() { m.run.CurrentWait };
				foreach (ForkTask t in m.run.Tasks)
					if (t.IsRunning)
						waits.Add(t.flow.Wait);
				foreach (TinyWait wait in waits)
				{
					if (wait?.Statement == null) continue;
					int line = wait.Statement.span.Line;
					if (line >= 1 && !m.declarationsByLine.ContainsKey(line))
						DrawWaitCell(CellRect(cellX, cellWidth, rows.Top(line), lineH), m, wait);
				}
			}
		}

		// ---- Variables view ------------------------------------------------------------------------
		// A table in place of the code: one row per variable the split view shows a value for, in code order:
		// its line, its role (In, Out, Ref, Loop, or none for a plain local), its type and name, and its value in
		// the same column (and width) as in the split view. Only the value can be edited, on the same terms.

		static List<VariableRow> VariableRows(Model m) => m.lines.rows;

		/// <summary>The rows' "[Role] type name" texts, one line each: what the table shows, selects and searches.</summary>
		static string VarsText(Model m)
		{
			if (m.varsText != null) return m.varsText;
			List<VariableRow> list = VariableRows(m);
			var sb = new StringBuilder();
			for (int i = 0; i < list.Count; i++) sb.Append(i > 0 ? "\n" : "").Append(list[i].Text);
			return m.varsText = sb.ToString();
		}

		static string VarsRichText(List<VariableRow> list)
		{
			StringBuilder sb = new();
			for (int i = 0; i < list.Count; i++)
				sb.Append(i > 0 ? "\n" : "").Append(CodeHighlight.ColoredRow(list[i], CodeStyles.Palette));
			return sb.ToString();
		}

		static int RowAt(string text, int index)
		{
			int row = 0;
			for (int i = 0; i < index && i < text.Length; i++)
				if (text[i] == '\n')
					row++;
			return row;
		}

		static Color CaretMarkColor => EditorGUIUtility.isProSkin ? Color.white : Color.black;

		/// <summary>The whole-word places of the word at <paramref name="caret"/> in the table's text (line = row), or none.</summary>
		static List<Occurrence> WordOccurrences(string text, int caret)
		{
			List<Occurrence> list = new();
			int start = Mathf.Clamp(caret, 0, text.Length), end = start;
			while (start > 0 && WordChar(text, start - 1)) start--;
			while (WordChar(text, end)) end++;
			if (end == start) return list;
			string word = text.Substring(start, end - start);
			int row = 0, next = 0;
			for (int i = text.IndexOf(word, StringComparison.Ordinal); i >= 0; i = text.IndexOf(word, i + word.Length, StringComparison.Ordinal))
			{
				if (WordChar(text, i - 1) || WordChar(text, i + word.Length)) continue;
				for (; next < i; next++)
					if (text[next] == '\n')
						row++;
				list.Add(new Occurrence { name = word, start = i, end = i + word.Length, line = row });
			}

			return list;
		}

		void DrawVariables(Rect area, float valueWidth, SerializedProperty property, Model m)
		{
			State state = StateOf(property);
			List<VariableRow> list = VariableRows(m);
			string text = VarsText(m), varsName = "TinyVars_" + FieldKey(property);
			float lineH = CodeLine;
			int visible = VisibleLines(m);
			float contentHeight = Mathf.Max(list.Count, visible) * lineH;
			float innerWidth = area.width - _barSpace;
			float maxScroll = Mathf.Max(0, contentHeight - area.height);
			Event e = Event.current;
			bool focused = GUI.GetNameOfFocusedControl() == varsName;
			List<Occurrence> matches = FindMatches(state, m);
			int caretRow = RowAt(text, state.varCursor);
			// The word at the caret (a role, a type or a name) and where else it is in the table.
			List<Occurrence> same = WordOccurrences(text, state.varCursor);

			// Whole rows, like the code.
			if (e.type == EventType.ScrollWheel && e.delta.y != 0 && maxScroll > 0 && area.Contains(e.mousePosition))
			{
				int step = Mathf.RoundToInt(e.delta.y);
				if (step == 0) step = e.delta.y > 0 ? 1 : -1;
				state.varScroll.y = Mathf.Clamp(state.varScroll.y + step * lineH, 0, maxScroll);
				e.Use();
			}

			if (focused)
			{
				if (TinyShortcuts.Match(e, out TinyCommand? command))
				{
					e.Use();
					if (command is TinyCommand c) RunCommand(c, property, m, state, false);
				}
				// The text can be selected and copied, not changed: typing, deleting, cutting and pasting are eaten.
				else if (e.type == EventType.KeyDown && !ActionKey(e) && (e.character != 0 || e.keyCode is KeyCode.Backspace
					         or KeyCode.Delete or KeyCode.Return or KeyCode.KeypadEnter or KeyCode.Tab))
					e.Use();
				else if (e.type == EventType.KeyDown && ActionKey(e) && e.keyCode is KeyCode.V or KeyCode.X or KeyCode.Z or KeyCode.Y)
					e.Use();
				else if ((e.type == EventType.ValidateCommand || e.type == EventType.ExecuteCommand) &&
				         e.commandName is "Cut" or "Paste" or "Delete" or "SoftDelete" or "Duplicate" or "UndoRedoPerformed")
					e.Use();
			}

			// The current match scrolled into view (to the middle) when it changed.
			if (state.findReveal && e.type == EventType.Repaint)
			{
				state.findReveal = false;
				if (matches.Count > 0)
				{
					float my = matches[Mathf.Clamp(state.findCurrent, 0, matches.Count - 1)].line * lineH;
					if (my < state.varScroll.y || my + lineH > state.varScroll.y + area.height)
					{
						state.varScroll.y = Mathf.Clamp(Mathf.Round((my - area.height / 2) / lineH) * lineH, 0, maxScroll);
						RepaintView();
					}
				}
			}

			state.varScroll = GUI.BeginScrollView(area, state.varScroll, new Rect(0, 0, innerWidth, contentHeight), false, false,
				GUIStyle.none, GUIStyle.none);
			state.varScroll.y = Mathf.Min(Mathf.Round(state.varScroll.y / lineH) * lineH, maxScroll);
			try
			{
				float numberWidth = NumberWidth(m.codeLineCount);
				float nameX = _breakWidth + _pointerWidth + numberWidth;
				float cellX = innerWidth - valueWidth - 4;
				float cellWidth = innerWidth - cellX;
				int first = Mathf.FloorToInt(state.varScroll.y / lineH);
				int last = Mathf.Min(list.Count, first + visible + 1);
				if (e.type == EventType.Repaint)
					for (int i = first; i < last; i++)
						CodeStyles.Gutter.Draw(new Rect(_breakWidth + _pointerWidth, i * lineH, numberWidth, lineH),
							new GUIContent(list[i].line.ToString(CultureInfo.InvariantCulture)), false, false, false, false);

				// All rows' "[Role] type name" as one text, like the code box: drawn in color, with the same text
				// see-through on top to select (across rows too) and copy. The text rect is as wide as the longest
				// row and a row taller than the rows, clipped to the column: a narrower one made the text editor
				// scroll its text inside it, so the selection no longer matched the drawn text.
				GUIStyle inputStyle = CodeStyles.CodeEdit(false);
				string longest = "";
				foreach (string rowText in text.Split('\n'))
					if (rowText.Length > longest.Length)
						longest = rowText;
				Rect column = new(nameX, 0, Mathf.Max(0, cellX - _codeGap - nameX), contentHeight);
				Rect textRect = new(0, 0, Mathf.Max(column.width, inputStyle.CalcSize(new GUIContent(longest)).x + 40),
					Mathf.Max(contentHeight, (list.Count + 1) * lineH));
				GUI.BeginGroup(column);
				if (e.type == EventType.Repaint)
				{
					GUIContent plain = new(text);
					if (focused && caretRow < list.Count)
						EditorGUI.DrawRect(new Rect(0, caretRow * lineH, column.width, lineH), OccurrenceColor);
					if (focused)
						foreach (Occurrence o in same)
						{
							Vector2 a = inputStyle.GetCursorPixelPosition(textRect, plain, o.start);
							Vector2 b = inputStyle.GetCursorPixelPosition(textRect, plain, o.end);
							EditorGUI.DrawRect(new Rect(a.x, a.y, Mathf.Max(2, b.x - a.x), lineH), OccurrenceColor);
						}
					for (int i = 0; i < matches.Count; i++)
					{
						Occurrence o = matches[i];
						if (o.line < first - 1 || o.line > last) continue;
						Vector2 a = inputStyle.GetCursorPixelPosition(textRect, plain, o.start);
						Vector2 b = inputStyle.GetCursorPixelPosition(textRect, plain, o.end);
						EditorGUI.DrawRect(new Rect(a.x, a.y, Mathf.Max(2, b.x - a.x), lineH),
							i == state.findCurrent ? CurrentMatchColor : MatchColor);
					}

					CodeStyles.CodeText(false).Draw(textRect, new GUIContent(VarsRichText(list)), false, false, false, false);
				}

				GUI.SetNextControlName(varsName);
				GUI.TextArea(textRect, text, inputStyle); // edits are eaten above, and the text is passed again every time
				if (focused && e.type == EventType.Repaint && FocusedTextEditor() is TextEditor editor && editor.text == text)
				{
					// The find bar closed: the caret and selection from before the search come back.
					if (state.selectStart >= 0)
					{
						editor.selectIndex = Mathf.Min(state.selectStart, text.Length);
						editor.cursorIndex = Mathf.Min(state.selectEnd, text.Length);
						state.selectStart = -1;
						RepaintView();
					}

					state.varCursor = editor.cursorIndex;
					state.varSelect = editor.selectIndex;
				}

				GUI.EndGroup();

				for (int i = first; i < last; i++)
				{
					VariableRow row = list[i];
					Rect cell = CellRect(cellX, cellWidth, i * lineH, lineH);
					if (row.header != null) DrawValueCell(cell, m, row.symbol, row.header.@default ?? row.header.computed, row.symbol.type);
					else if (row.declaration.isRef) DrawRefCell(cell, property, m, row.symbol);
					else DrawValueCell(cell, m, row.symbol, row.declaration.initializer, row.symbol.type);
				}
			}
			finally
			{
				GUI.EndScrollView();
			}

			// Marks: the find matches, and the row of the caret on top.
			DrawScrollBar(FieldKey(property) + "/state", new Rect(area.x + innerWidth + _barGap, area.y, _barWidth, area.height), ref state.varScroll.y, contentHeight,
				strip =>
				{
					float h = Mathf.Max(2, Mathf.Round(lineH / contentHeight * strip.height));

					void Mark(int row, Color color)
					{
						if (row < 0 || row >= list.Count) return;
						float y = Mathf.Min(strip.y + Mathf.Floor(row * lineH / contentHeight * strip.height), strip.yMax - h);
						EditorGUI.DrawRect(new Rect(strip.x, y, strip.width, h), color);
					}

					foreach (Occurrence o in same) Mark(o.line, NameMarkColor);
					foreach (Occurrence o in matches) Mark(o.line, SearchMarkColor);
					Mark(caretRow, CaretMarkColor);
				});
		}


		// ---- Scroll bar -----------------------------------------------------------------------------
		// One bar right of the code (and of the variables table) for scrolling and for the marks: the whole
		// content in the box's height, a tick where the pointers,
		// breakpoints, errors, warnings, find matches and the occurrences of the name at the caret are, and a
		// see-through, framed thumb over the lines in view (the ticks on top). Dragging the thumb scrolls by whole lines; a click beside it
		// centers that spot (and the drag goes on from there). Always shown, even when everything fits.

		const float _barWidth = 9;
		/// <summary>The gap between the code (or the table) and the bar.</summary>
		const float _barGap = 2;
		const float _barSpace = _barWidth + _barGap;
		/// <summary>The marks are thin lines in the middle of the bar, drawn over the thumb.</summary>
		const float _markWidth = 3;
		const float _minThumb = 12;
		static float _thumbGrab;
		/// <summary>
		/// The bar being dragged, by its key. The drag is kept here, not just in hotControl: the control id follows
		/// the number of controls drawn before the bar, which changes from event to event, and a changed id lost the drag.
		/// </summary>
		static string _draggedBar;

		static void DrawScrollBar(string key, Rect bar, ref float scrollY, float contentHeight, Action<Rect> marks)
		{
			int id = GUIUtility.GetControlID(FocusType.Passive);
			Event e = Event.current;
			float lineH = CodeLine, view = bar.height, max = Mathf.Max(0, contentHeight - view);
			float thumbH = Mathf.Min(bar.height, Mathf.Max(_minThumb, view / contentHeight * bar.height));
			float track = bar.height - thumbH;
			Rect thumb = new(bar.x + 1, bar.y + (max > 0 ? scrollY / max * track : 0), bar.width - 2, thumbH);

			float ScrollFor(float thumbTop) =>
				track <= 0 ? 0 : Mathf.Clamp(Mathf.Round(thumbTop / track * max / lineH) * lineH, 0, max);

			bool dragging = _draggedBar == key;
			// A press missed its release (let go outside the editor): a new press ends the old drag.
			if (dragging && e.rawType == EventType.MouseDown && !bar.Contains(e.mousePosition))
			{
				_draggedBar = null;
				dragging = false;
			}
			if (dragging && GUIUtility.hotControl != id) GUIUtility.hotControl = id;
			switch (dragging ? e.rawType : e.GetTypeForControl(id))
			{
				case EventType.MouseDown when e.button == 0 && bar.Contains(e.mousePosition):
					if (thumb.Contains(e.mousePosition))
					{
						_thumbGrab = e.mousePosition.y - thumb.y;
					}
					else
					{
						float y = (e.mousePosition.y - bar.y) / bar.height * contentHeight;
						scrollY = Mathf.Clamp(Mathf.Round((y - view / 2) / lineH) * lineH, 0, max);
						_thumbGrab = thumbH / 2;
					}

					GUIUtility.hotControl = id;
					_draggedBar = key;
					e.Use();
					RepaintView();
					break;
				case EventType.MouseDrag when dragging:
					scrollY = ScrollFor(e.mousePosition.y - _thumbGrab - bar.y);
					e.Use();
					RepaintView();
					break;
				case EventType.MouseUp when dragging:
					_draggedBar = null;
					GUIUtility.hotControl = 0;
					e.Use();
					break;
				case EventType.Repaint:
				{
					bool pro = EditorGUIUtility.isProSkin;
					// The background is drawn 3 px, the thumb 2 px past the bar at both ends.
					EditorGUI.DrawRect(new Rect(bar.x, bar.y - 3, bar.width, bar.height + 6), pro ? new Color(0, 0, 0, 0.2f) : new Color(0, 0, 0, 0.08f));
					bool active = dragging, hover = bar.Contains(e.mousePosition);
					float alpha = (active ? 0.3f : hover ? 0.22f : 0.14f) * (pro ? 1 : 0.6f);
					Color tint = pro ? Color.white : Color.black;
					Rect drawn = new(thumb.x, thumb.y - 2, thumb.width, thumb.height + 4);
					EditorGUI.DrawRect(drawn, new Color(tint.r, tint.g, tint.b, alpha));
					Color frame = new(tint.r, tint.g, tint.b, Mathf.Min(1, alpha * 2.5f));
					EditorGUI.DrawRect(new Rect(drawn.x, drawn.y, drawn.width, 1), frame);
					EditorGUI.DrawRect(new Rect(drawn.x, drawn.yMax - 1, drawn.width, 1), frame);
					EditorGUI.DrawRect(new Rect(drawn.x, drawn.y + 1, 1, drawn.height - 2), frame);
					EditorGUI.DrawRect(new Rect(drawn.xMax - 1, drawn.y + 1, 1, drawn.height - 2), frame);
					marks?.Invoke(new Rect(Mathf.Round(bar.x + (bar.width - _markWidth) / 2), bar.y, _markWidth, bar.height));
					break;
				}
			}
		}

		static Color SearchMarkColor => new(0.35f, 0.85f, 0.35f);
		static Color NameMarkColor => EditorGUIUtility.isProSkin ? new Color(0.75f, 0.75f, 0.75f) : new Color(0.4f, 0.4f, 0.4f);

		/// <summary>The bar's ticks, painted over its thumb.</summary>
		static void DrawMarks(Rect strip, float contentHeight, State state, Model m, RowMap rows)
		{
			float h = Mathf.Max(2, Mathf.Round(CodeLine / contentHeight * strip.height));

			void Mark(int line, Color color)
			{
				if (line < 1 || line > m.codeLineCount) return;
				float y = Mathf.Min(strip.y + Mathf.Floor(rows.Top(line) / contentHeight * strip.height),
					strip.yMax - h);
				EditorGUI.DrawRect(new Rect(strip.x, y, strip.width, h), color);
			}

			// The least important first: later marks paint over earlier ones on the same pixels.
			if (state.caretName != null)
				foreach (Occurrence o in IdentifiersOf(state, m))
					if (o.name == state.caretName)
						Mark(o.line, NameMarkColor);
			foreach (Occurrence o in FindMatches(state, m)) Mark(o.line, SearchMarkColor);
			if (m.result != null)
				foreach (Diagnostic d in m.result.Diagnostics)
					if (!d.IsError)
						Mark(d.Line, CodeStyles.WarningColor);
			foreach (int line in m.field.Breakpoints) Mark(line, _breakColor);
			if (m.Active)
			{
				// The main pointer in the state's color (yellow paused, blue running), the forks' paler.
				Color tint = CodeStyles.StateTint(!m.Running);
				Color fork = Color.Lerp(tint, Color.white, 0.5f);
				foreach (ForkTask t in m.run.Tasks)
					if (t.IsRunning && t.Fork.body != null && t.flow.CurrentStatement != null)
						Mark(t.flow.CurrentStatement.span.Line, fork);
				if (m.run.CurrentStatement != null) Mark(m.run.CurrentStatement.span.Line, tint);
			}

			if (m.result != null)
				foreach (Diagnostic d in m.result.Diagnostics)
					if (d.IsError)
						Mark(d.Line, ErrorMarkColor);
			if (m.run != null && m.run.Status == ExecutionStatus.Failed && m.run.Error != null)
				Mark(m.run.Error.Line, ErrorMarkColor);
		}

		// ---- Breakpoints --------------------------------------------------------------------------
		// A click in the column left of the line numbers toggles a line's breakpoint (a red dot). They
		// are saved with the field; only a run started in debug mode stops at them.

		// A breakpoint leans purple and an error mark orange, so the two reds tell apart in the bar.
		static readonly Color _breakColor = new(0.8f, 0.2f, 0.45f);
		static Color ErrorMarkColor => EditorGUIUtility.isProSkin ? new Color(1f, 0.42f, 0.22f) : new Color(0.85f, 0.25f, 0.05f);

		/// <summary>
		/// A set breakpoint is a red ●; the mouse over an empty line shows a dimmed one (a click sets it),
		/// over a set one a white one (a click clears it). The control id is always taken, so the code
		/// area's id never shifts.
		/// </summary>
		void DrawBreakpoints(Rect column, Rect visible, SerializedProperty property, State state, Model m, RowMap rows,
			int first, int last)
		{
			int id = GUIUtility.GetControlID(FocusType.Passive);
			float lineH = CodeLine;
			Event e = Event.current;
			IReadOnlyList<int> lines = m.field.Breakpoints;
			int hover = TrackHoverLine(column, visible, state, rows, ref state.breakHover);
			// A statement over several lines has its breakpoint on its first line.
			if (hover > 0) hover = StatementFirstLine(m.code, hover);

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
					GUIContent content = new("●");
					// A method's Run ignores them: they show dimmed except while a debug run goes.
					bool live = m.field.Script.Kind.RunsOverTime() || (m.Active && m.run.IsDebug);
					for (int i = first; i < last; i++)
					{
						int line = i + 1;
						bool on = lines != null && lines.Contains(line);
						bool hovered = line == hover;
						if (!on && !hovered) continue;
						style.normal.textColor =
							on ? (hovered ? Color.white : live ? _breakColor : Dimmed(_breakColor)) : Dimmed(_breakColor);
						style.Draw(new Rect(column.x, rows.Top(line) + _rowNudge, column.width, lineH), content, false, false,
							false, false);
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
		static GUIStyle GutterMark() => new(CodeStyles.Gutter)
			{ alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0) };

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
			if (e.type == EventType.MouseLeaveWindow) state.mouseOut = true;
			else if (e.type == EventType.MouseMove || e.type == EventType.MouseEnterWindow ||
			         e.type == EventType.MouseDown) state.mouseOut = false;

			int hover = 0;
			if (!state.mouseOut && column.Contains(e.mousePosition) && visible.Contains(e.mousePosition))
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

		/// <summary>The first line of the statement <paramref name="line"/> belongs to (itself unless it goes on with the one above).</summary>
		static int StatementFirstLine(string code, int line)
		{
			int first = 1;
			TokenKind last = TokenKind.NewLine;
			foreach (Token t in Lexer.Tokenize(code, new DiagnosticBag()))
			{
				if (t.kind == TokenKind.NewLine || t.kind == TokenKind.Indent || t.kind == TokenKind.Dedent || t.kind == TokenKind.EndOfFile)
				{
					last = t.kind;
					continue;
				}
				if (last == TokenKind.NewLine || last == TokenKind.Indent || last == TokenKind.Dedent) first = t.span.Line;
				last = t.kind;
				if (t.span.Line > line) break;
				// A string over several lines holds the lines it spans.
				int end = t.span.Line;
				for (int i = t.span.Start; i < t.span.End && i < code.Length; i++)
					if (code[i] == '\n')
						end++;
				if (line <= end) return first;
			}

			return line;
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
				if (text[i] == '\n')
					n++;
			return n;
		}

		// ---- Undo ---------------------------------------------------------------------------------
		// Every code edit is a Unity Undo step on the serialized code, so Ctrl+Z / Ctrl+Y (and Edit >
		// Undo) work while typing and the Inspector, scene and prefab stay in step. Keystrokes are
		// grouped like in a code editor: one step per run of typing or of deleting at one place, which
		// ends after a pause, at a new word, at a line break, when the caret jumps, or at a paste or a
		// replaced selection. After an undo or redo the caret goes to where the text changed.

		internal enum EditKind { None, Insert, Delete }

		const double _burstPause = 1.0;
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
			public State state;
			public int beforeCursor, beforeSelect, afterCursor;
		}

		/// <summary>The caret of each code-edit Undo step, by Undo group.</summary>
		static readonly Dictionary<int, CaretStep> _caretSteps = new();

		/// <summary>An undo puts the caret (and selection) back where it was before the edit; a redo puts it where the edit left it.</summary>
		static void OnUndoRedo(in UndoRedoInfo info)
		{
			if (!_caretSteps.TryGetValue(info.undoGroup, out CaretStep step)) return;
			step.state.undoCursor = info.isRedo ? step.afterCursor : step.beforeCursor;
			step.state.undoSelect = info.isRedo ? step.afterCursor : step.beforeSelect;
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
			EditKind kind = removed == 0 && inserted > 0 ? EditKind.Insert :
				inserted == 0 && removed > 0 ? EditKind.Delete : EditKind.None;
			string typed = kind == EditKind.Insert ? after.Substring(start, inserted) : "";
			double now = EditorApplication.timeSinceStartup;

			bool joins = state.burstGroup >= 0 && kind != EditKind.None && kind == state.burstKind &&
			             now - state.burstTime < _burstPause && state.seenUndo == _undoCount;
			if (joins && kind == EditKind.Insert)
			{
				// One character typed right after the last one, and not the start of a new word or line.
				bool newWord = typed.Length > 0 && !char.IsWhiteSpace(typed[0]) && start > 0 &&
				               char.IsWhiteSpace(after[start - 1]) && after[start - 1] != _nbsp;
				joins = start == state.burstEnd && typed.Length == 1 && typed[0] != '\n' && !newWord;
			}
			else if (joins && kind == EditKind.Delete)
			{
				// Backspace keeps the caret at the left of what it removed; Delete keeps it in place.
				joins = start + removed == state.burstEnd || start == state.burstEnd;
			}

			if (!joins) Undo.IncrementCurrentGroup();
			// A paste, a replaced selection or a typed line break is a step of its own.
			state.burstSingle =
				kind == EditKind.Insert ? typed.Length == 1 && typed[0] != '\n' : kind == EditKind.Delete;
			state.burstKind = kind;
			state.burstTime = now;
			state.burstEnd = start + inserted;
			state.seenUndo = _undoCount;
			return joins;
		}

		/// <summary>
		/// Names the Undo step of the applied code edit, and folds it into the burst's step when it joins it.
		/// Remembers the step's caret: <see cref="State.cursor"/> still holds the caret from before the
		/// edit, <paramref name="afterCursor"/> is where the edit left it.
		/// </summary>
		static void EndCodeEdit(State state, bool joins, int afterCursor)
		{
			Undo.SetCurrentGroupName("Edit Code");
			int group = joins ? state.burstGroup : Undo.GetCurrentGroup();
			if (joins) Undo.CollapseUndoOperations(state.burstGroup);
			if (joins && _caretSteps.TryGetValue(group, out CaretStep step)) step.afterCursor = afterCursor;
			else
				_caretSteps[group] = new CaretStep
				{
					state = state, beforeCursor = state.cursor, beforeSelect = state.select, afterCursor = afterCursor
				};
			state.burstGroup = state.burstSingle ? group : -1;
			Undo.IncrementCurrentGroup();
		}

		/// <summary>
		/// After an undo or redo, the focused code area shows the restored text with the caret where
		/// the text changed, instead of keeping a caret that may now be anywhere. Call before the TextArea.
		/// </summary>
		static void FollowUndo(State state, string code)
		{
			if (state.seenUndo == _undoCount) return;
			state.seenUndo = _undoCount;
			state.burstGroup = -1;
			int cursor = state.undoCursor, select = state.undoSelect;
			state.undoCursor = -1;
			if (!(FocusedTextEditor() is TextEditor te) || te.text == code) return;
			if (cursor < 0)
			{
				// Not one of this box's recorded steps: put the caret at the end of the change.
				Diff(te.text, code, out int start, out _, out int inserted);
				cursor = select = start + inserted;
			}

			RequestCaret(state, cursor, select, code);
		}

		/// <summary>
		/// Asks for the code box's caret and selection (display indices), and the text to show with them when the
		/// code was changed outside the TextArea. Every caret move that isn't the TextArea's own goes through here, and
		/// <see cref="ApplyCaret"/> applies it in one place, right after the TextArea; the box then scrolls to it.
		/// </summary>
		static void RequestCaret(State state, int cursor, int select, string text = null)
		{
			state.requestCursor = cursor;
			state.requestSelect = select;
			state.requestText = text;
			RepaintView();
		}

		/// <summary>
		/// Right after the code TextArea: puts a requested caret in (giving the box the focus first, when it has
		/// none); otherwise, after a key used before the TextArea (a shortcut, a handled Tab, the completion list's
		/// arrows ...), puts back the caret the TextArea moved in that used event (to the start, the view following
		/// it). Then keeps the caret out of the display tabs and remembers it.
		/// </summary>
		static void ApplyCaret(State state, string controlName, bool focused, TextEditor kept, int keepCursor, int keepSelect)
		{
			if (!InEditorView) return;
			if (state.requestCursor >= 0 && !focused)
			{
				GUI.FocusControl(controlName);
				return;
			}

			if (!focused || !(FocusedTextEditor() is TextEditor te)) return;
			if (state.requestCursor >= 0)
			{
				if (state.requestText != null) te.text = state.requestText;
				te.cursorIndex = Mathf.Clamp(state.requestCursor, 0, te.text.Length);
				te.selectIndex = Mathf.Clamp(state.requestSelect, 0, te.text.Length);
				state.requestCursor = -1;
				state.requestText = null;
				state.vScrollCaret = state.hScrollCaret = -1;
			}
			else if (kept == te)
			{
				te.cursorIndex = keepCursor;
				te.selectIndex = keepSelect;
			}

			KeepCaretOutOfTabs(state, te);
			state.cursor = te.cursorIndex;
			state.select = te.selectIndex;
		}

		// ---- Tabs ------------------------------------------------------------------------------
		// The text engine draws a real tab about eight characters wide, and IMGUI has no setting for
		// it. So the code box never shows a real tab: it edits a display text where every tab is two
		// no-break spaces (U+00A0, as wide as a space in the monospace code font), and turns each pair
		// back into a tab when it stores the code. Ordinary spaces are never touched, so a line that
		// starts with spaces stays a compile error. A no-break space typed or pasted into the box is
		// read the same way (a pair is a tab, a lone one is dropped).

		const char _nbsp = '\u00A0';
		static readonly string _displayTab = new(_nbsp, CodeStyles.TabWidth);

		static string FromDisplay(string text)
		{
			if (text.IndexOf(_nbsp) < 0 && text.IndexOf(_softMark) < 0) return text;
			StringBuilder sb = new(text.Length);
			int i = 0;
			while (i < text.Length)
			{
				// A soft break of word wrap: its mark, line break and indent are dropped.
				if (text[i] == _softMark)
				{
					i++;
					if (i < text.Length && text[i] == '\n')
						for (i++; i < text.Length && text[i] == _nbsp; i++) { }
					continue;
				}

				if (text[i] != _nbsp)
				{
					sb.Append(text[i++]);
					continue;
				}

				int run = 0;
				while (i + run < text.Length && text[i + run] == _nbsp) run++;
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
				if (text[index + k] != _nbsp)
					return false;
			return TabOffset(text, index) == 0;
		}

		/// <summary>How far <paramref name="index"/> is into a display tab: 0 on a tab boundary.</summary>
		static int TabOffset(string text, int index)
		{
			int runStart = index;
			while (runStart > 0 && text[runStart - 1] == _nbsp) runStart--;
			return (index - runStart) % CodeStyles.TabWidth;
		}

		/// <summary>
		/// A double-click on indentation selects only that line's tabs: the TextEditor's word selection
		/// would also take the line break and the end of the line above. Returns false when the click is
		/// not on a tab (the TextEditor then selects the word as usual).
		/// </summary>
		static bool SelectTabRun(State state, Rect textRect, string text, Vector2 clickAt, GUIStyle style)
		{
			int index = style.GetCursorStringIndex(textRect, new GUIContent(text), clickAt);
			// The click may land just before or just after a tab's space.
			if ((index >= text.Length || text[index] != _nbsp) && index > 0 && index - 1 < text.Length &&
			    text[index - 1] == _nbsp) index--;
			if (index < 0 || index >= text.Length || text[index] != _nbsp) return false;
			int start = index, end = index;
			while (start > 0 && text[start - 1] == _nbsp) start--;
			while (end < text.Length && text[end] == _nbsp) end++;
			RequestCaret(state, end, start);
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
		static void KeepCaretOutOfTabs(State state, TextEditor te)
		{
			string t = te.text;

			int Fix(int index, int previous)
			{
				// In a soft break: on to the next row's text, or back to the end of the row when leaving it to the left.
				if (SoftBreakAt(t, index, out int softStart, out int softEnd) && index > softStart && index < softEnd)
					return previous == softEnd && index < previous ? softStart : softEnd;
				if (index <= 0 || index >= t.Length || t[index] != _nbsp || t[index - 1] != _nbsp) return index;
				int offset = TabOffset(t, index);
				if (offset == 0) return index;
				return index >= previous ? index + (CodeStyles.TabWidth - offset) : index - offset;
			}

			int cursor = Fix(te.cursorIndex, state.cursor);
			int select = te.hasSelection ? Fix(te.selectIndex, state.select) : cursor;
			if (cursor != te.cursorIndex || select != te.selectIndex)
			{
				te.cursorIndex = cursor;
				te.selectIndex = select;
			}
		}


		static HashSet<int> PointerLines(Model m, out HashSet<int> forkLines)
		{
			HashSet<int> pointers = new();
			forkLines = new HashSet<int>();
			if (!m.Active) return pointers;
			Statement s = m.run.CurrentStatement;
			if (s != null) pointers.Add(s.span.Line);
			foreach (ForkTask t in m.run.Tasks)
			{
				if (!t.IsRunning) continue;
				forkLines.Add(t.ForkStatement.span.Line);
				if (t.Fork.body != null && t.flow.CurrentStatement != null)
					pointers.Add(t.flow.CurrentStatement.span.Line);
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
			return _width = longest.Length == 0 ? 0 : CodeStyles.CodeInput.CalcSize(new GUIContent(longest)).x;
		}

		static string _numbers = "";
		static RowMap _numbersFor;

		/// <summary>The line numbers, each on its line's first row (cached for the last row map).</summary>
		static string LineNumbers(RowMap rows)
		{
			if (rows == _numbersFor) return _numbers;
			StringBuilder sb = new();
			for (int i = 1; i <= rows.LineCount; i++)
			{
				if (i > 1) sb.Append('\n', rows.start[i - 1] - rows.start[i - 2]);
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
			if (m.run == null && m.script != null) m.run = m.field.Script.GetExecution(m.script);
			return m.run;
		}

		// ---- Find / replace -------------------------------------------------------------------------
		// Ctrl+F in the code opens a bar above the code box: the find text, match case, whole word, the
		// count, previous / next and close. Ctrl+H adds a row with the replace text, Replace and All. Enter
		// goes to the next match (Shift+Enter the previous one), Esc closes the bar and selects the match.

		static string FieldKey(SerializedProperty p) =>
			p.serializedObject.targetObject.GetEntityId() + "_" + p.propertyPath;

		/// <summary>Ctrl on Windows and Linux, Cmd on macOS.</summary>
		static bool ActionKey(Event e) => Application.platform == RuntimePlatform.OSXEditor ? e.command : e.control;

		static float FindHeight(State s) =>
			s.findOpen ? (s.replaceOpen && CodeStyles.View != CodeView.Variables ? 2 : 1) * (Line + _spacing) : 0;

		// Green: amber would read as a warning in the marker strip.
		static Color MatchColor => new(0.35f, 0.85f, 0.35f, 0.22f);
		static Color CurrentMatchColor => new(0.35f, 0.85f, 0.35f, 0.5f);

		/// <summary>Opens the bar (and with <paramref name="replace"/> the replace row) and focuses its field.</summary>
		static void OpenFind(State s, bool replace, string selected)
		{
			bool wasOpen = s.findOpen;
			s.findOpen = true;
			if (replace) s.replaceOpen = true;
			if (!string.IsNullOrEmpty(selected) && selected.IndexOf('\n') < 0) s.findText = selected;
			if (replace) s.focusReplace = true;
			else s.focusFind = true;
			if (!wasOpen || !string.IsNullOrEmpty(selected)) s.findFromCaret = true;
			RepaintView();
		}

		static bool WordChar(string text, int i) =>
			i >= 0 && i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_');

		/// <summary>The find text's matches in the code, with their spans in the display text; none while the bar is closed.</summary>
		static List<Occurrence> FindMatches(State s, Model m)
		{
			List<Occurrence> list = new();
			string find = s.findText, code = m.code;
			if (!s.findOpen || string.IsNullOrEmpty(find)) return list;
			StringComparison comparison = s.matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
			if (CodeStyles.View == CodeView.Variables)
			{
				// The table's text: line is the row (from 0), start and end are in the text.
				string text = VarsText(m);
				int row = 0, next = 0;
				for (int i = text.IndexOf(find, comparison); i >= 0; i = text.IndexOf(find, i + find.Length, comparison))
				{
					if (s.wholeWord && (WordChar(text, i - 1) || WordChar(text, i + find.Length))) continue;
					for (; next < i; next++)
						if (text[next] == '\n')
							row++;
					list.Add(new Occurrence { start = i, end = i + find.Length, line = row, codeStart = i });
				}

				return list;
			}

			DisplayMap map = new(code);
			int lines = 1, at = 0;
			for (int i = code.IndexOf(find, comparison); i >= 0; i = code.IndexOf(find, i + find.Length, comparison))
			{
				if (s.wholeWord && (WordChar(code, i - 1) || WordChar(code, i + find.Length))) continue;
				for (; at < i; at++)
					if (code[at] == '\n')
						lines++;
				int start = map.Start(i);
				list.Add(new Occurrence { start = start, end = map.End(i + find.Length), line = lines, codeStart = i });
			}

			return list;
		}

		/// <summary>A shortcut (or a context menu item) of the code box, or (<paramref name="inCode"/> false) of the variables table.</summary>
		void RunCommand(TinyCommand command, SerializedProperty property, Model m, State state, bool inCode)
		{
			switch (command)
			{
				case TinyCommand.Find or TinyCommand.Replace:
					string selected = FocusedTextEditor() is TextEditor te ? te.SelectedText : "";
					OpenFind(state, inCode && command == TinyCommand.Replace, inCode ? FromDisplay(selected) : selected);
					break;
				// GUI.TextArea uses up every key without a character, so the Save shortcut never saw it in the code.
				case TinyCommand.Save:
					EditorApplication.delayCall += () => EditorApplication.ExecuteMenuItem("File/Save");
					break;
				case TinyCommand.Rename or TinyCommand.GoToDeclaration or TinyCommand.Info when inCode:
					RunAt(command, property, m, state, CodeIndex(m.display, state.cursor));
					break;
				case TinyCommand.Complete when inCode:
					// Opened in the next pass, like the list a typed letter opens: opened in the key's own (then used) pass it stayed shut.
					CompletionOf(property).pendingOpen = int.MaxValue;
					RepaintView();
					break;
				case TinyCommand.MoveLinesUp or TinyCommand.MoveLinesDown when inCode:
					MoveLines(property, m, state, command == TinyCommand.MoveLinesUp ? -1 : 1);
					break;
				case TinyCommand.Format when inCode:
					string formatted = Formatter.Format(m.code);
					if (formatted == m.code) break;
					int caret = SameSpot(m.code, CodeIndex(m.display, state.cursor), formatted);
					SetCode(property, m, formatted, "Format TinyLang code", caret);
					ShowEdit(state, formatted, caret);
					break;
			}
		}

		/// <summary>Moves the caret's line, or every line the selection touches, one line up or down; the selection moves with them.</summary>
		void MoveLines(SerializedProperty property, Model m, State state, int direction)
		{
			string code = m.code;
			int cursor = CodeIndex(m.display, state.cursor), select = CodeIndex(m.display, state.select);
			int from = Mathf.Min(cursor, select), to = Mathf.Max(cursor, select);
			// A selection that ends at a line's start doesn't take that line.
			if (to > from && code[to - 1] == '\n') to--;
			int start = from == 0 ? 0 : code.LastIndexOf('\n', from - 1) + 1;
			int end = code.IndexOf('\n', to);
			if (end < 0) end = code.Length;
			string block = code.Substring(start, end - start);

			string moved;
			int shift;
			if (direction < 0)
			{
				if (start == 0) return;
				int previous = start == 1 ? 0 : code.LastIndexOf('\n', start - 2) + 1;
				string line = code.Substring(previous, start - 1 - previous);
				moved = code.Substring(0, previous) + block + "\n" + line + code.Substring(end);
				shift = -(line.Length + 1);
			}
			else
			{
				if (end == code.Length) return;
				int next = code.IndexOf('\n', end + 1);
				if (next < 0) next = code.Length;
				string line = code.Substring(end + 1, next - end - 1);
				moved = code.Substring(0, start) + line + "\n" + block + code.Substring(next);
				shift = line.Length + 1;
			}

			SetCode(property, m, moved, direction < 0 ? "Move Lines Up" : "Move Lines Down", cursor + shift);
			RequestCaret(state, ToDisplayIndex(moved, cursor + shift), ToDisplayIndex(moved, select + shift), ToDisplay(moved));
		}

		/// <summary>
		/// Tab with a selection over more than one line: one tab at the start of every line it touches (not one that it
		/// only reaches the start of), the selection kept over them. False when the selection is within one line.
		/// </summary>
		bool IndentLines(SerializedProperty property, Model m, State state, int displayCursor, int displaySelect)
		{
			string code = m.code;
			int cursor = CodeIndex(m.display, displayCursor), select = CodeIndex(m.display, displaySelect);
			int from = Mathf.Min(cursor, select), to = Mathf.Max(cursor, select);
			if (to > from && code[to - 1] == '\n') to--;
			if (code.IndexOf('\n', from, to - from) < 0) return false;

			List<int> starts = new() { from == 0 ? 0 : code.LastIndexOf('\n', from - 1) + 1 };
			for (int i = code.IndexOf('\n', from); i >= 0 && i < to; i = code.IndexOf('\n', i + 1)) starts.Add(i + 1);
			StringBuilder sb = new(code);
			for (int i = starts.Count - 1; i >= 0; i--) sb.Insert(starts[i], '\t');
			string indented = sb.ToString();

			// An index moves by the tabs put in before it; one at the first line's start stays before its tab.
			int Shifted(int index) => index + starts.Count(at => at < index);
			SetCode(property, m, indented, "Indent Lines", Shifted(cursor));
			RequestCaret(state, ToDisplayIndex(indented, Shifted(cursor)), ToDisplayIndex(indented, Shifted(select)), ToDisplay(indented));
			return true;
		}

		/// <summary>Shows a code change made outside the TextArea in the code box, with the caret at a code index.</summary>
		static void ShowEdit(State state, string code, int caret)
		{
			int at = ToDisplayIndex(code, caret);
			RequestCaret(state, at, at, ToDisplay(code));
		}

		/// <summary>The index in <paramref name="after"/> with as many non-space characters before it as <paramref name="index"/> has in <paramref name="before"/>.</summary>
		static int SameSpot(string before, int index, string after)
		{
			int count = 0;
			for (int i = 0; i < index; i++)
				if (!char.IsWhiteSpace(before[i]))
					count++;
			int j = 0;
			for (; j < after.Length && count > 0; j++)
				if (!char.IsWhiteSpace(after[j]))
					count--;
			return j;
		}

		void DrawFind(Rect r, SerializedProperty property, Model m)
		{
			State s = StateOf(property);
			if (!s.findOpen) return;
			string key = FieldKey(property), findName = "TinyFind_" + key, replaceName = "TinyReplace_" + key;
			Event e = Event.current;
			string focused = GUI.GetNameOfFocusedControl();
			List<Occurrence> matches = FindMatches(s, m);

			if (e.type == EventType.KeyDown && (focused == findName || focused == replaceName))
			{
				TinyCommand? command = null;
				// Ctrl+F / Ctrl+H in its own field closes it (the bar, the replace row); in the other one it moves there.
				if (e.keyCode == KeyCode.Escape || (TinyShortcuts.Match(e, out command) && command == TinyCommand.Find && focused == findName))
				{
					e.Use();
					CloseFind(s, property, true);
					return;
				}

				if (command != null)
				{
					e.Use();
					if (command == TinyCommand.Find) s.focusFind = true;
					else if (command == TinyCommand.Replace && focused == replaceName)
					{
						s.replaceOpen = false;
						s.focusFind = true;
					}
					else if (command == TinyCommand.Replace && CodeStyles.View != CodeView.Variables)
					{
						s.replaceOpen = true;
						s.focusReplace = true;
					}
					RepaintView();
				}

				if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
				{
					e.Use();
					if (focused == replaceName) ReplaceCurrent(property, m, s, matches);
					else StepMatch(s, matches.Count, e.shift ? -1 : 1);
				}
				// Enter's character event too: the text field would end its editing on it.
				else if (e.character == '\n' || e.character == '\r') e.Use();
			}

			// Both rows' buttons take the same block at the right, in whole pixels so the rows line up: Aa ab ↑ ↓,
			// 3 px apart ⇄ above; Replace Next and All below.
			const float small = _toggleWidth, gap = 4, toggleGap = 3;
			float h = Line, block = small * 5 + toggleGap, left = Mathf.Round(r.xMax - block);
			Rect matchCase = new(left, r.y, small, h),
				word = new(left + small, r.y, small, h),
				previous = new(word.xMax, r.y, small, h),
				next = new(previous.xMax, r.y, small, h),
				replace = new(next.xMax + toggleGap, r.y, small, h);
			Rect field = new(r.x, r.y, left - gap - r.x, h);

			EditorGUI.BeginChangeCheck();
			GUI.SetNextControlName(findName);
			s.findText = EditorGUI.TextField(field, s.findText);
			if (Command(matchCase, CommandStyle.Left, new GUIContent("Aa", "Match case"), true, false, toggled: s.matchCase))
				{ s.matchCase = !s.matchCase; GUI.changed = true; }
			if (Command(word, CommandStyle.Mid, new GUIContent("ab", "Whole word"), true, false, toggled: s.wholeWord))
				{ s.wholeWord = !s.wholeWord; GUI.changed = true; }
			if (EditorGUI.EndChangeCheck())
			{
				s.findFromCaret = true;
				matches = FindMatches(s, m);
			}

			// Not in the event that opened it: the code box has used that key event, and in a used event the
			// field has no id to focus (the next event, a layout, has).
			if (s.focusFind && e.type != EventType.Used)
			{
				s.focusFind = false;
				EditorGUI.FocusTextInControl(findName);
				RepaintView();
			}

			if (s.findFromCaret)
			{
				// The first match from the caret (or the selection's start) on.
				s.findFromCaret = false;
				int caret = CodeStyles.View == CodeView.Variables ? Mathf.Min(s.varCursor, s.varSelect) : Mathf.Min(s.cursor, s.select);
				s.findCurrent = Mathf.Max(0, matches.FindIndex(o => o.start >= caret));
				s.findReveal = true;
			}

			s.findCurrent = matches.Count == 0 ? 0 : Mathf.Clamp(s.findCurrent, 0, matches.Count - 1);

			string counted = matches.Count > 0 ? (s.findCurrent + 1) + " of " + matches.Count :
				s.findText.Length > 0 ? "No results" : "";
			// The count sits inside the find field, at its right end.
			_countStyle ??= new GUIStyle(CodeStyles.Summary) { alignment = TextAnchor.MiddleRight };
			GUI.Label(new Rect(field.xMax - 84, r.y, 80, h), counted, _countStyle);
			bool any = matches.Count > 0;
			if (Command(previous, CommandStyle.Mid, new GUIContent("↑", "Previous match (Shift+Enter)"), any, false))
				StepMatch(s, matches.Count, -1);
			if (Command(next, CommandStyle.Right, new GUIContent("↓", "Next match (Enter)"), any, false))
				StepMatch(s, matches.Count, 1);

			bool canReplace = CodeStyles.View != CodeView.Variables; // nothing to replace in the table
			if (Command(replace, CommandStyle.Single, new GUIContent("⇄", "Replace: " + (s.replaceOpen ? "On" : "Off")), canReplace, false,
				    toggled: s.replaceOpen && canReplace))
			{
				s.replaceOpen = !s.replaceOpen;
				if (s.replaceOpen) s.focusReplace = true;
			}

			if (!s.replaceOpen || !canReplace) return;
			float y = r.y + h + _spacing;
			// Replace Next under Aa ab ↑ ↓, All under ⇄.
			Rect one = new(left, y, small * 4, h), all = new(replace.x, y, small, h);
			GUI.SetNextControlName(replaceName);
			s.replaceText = EditorGUI.TextField(new Rect(r.x, y, field.width, h), s.replaceText);
			if (s.focusReplace && e.type != EventType.Used)
			{
				s.focusReplace = false;
				EditorGUI.FocusTextInControl(replaceName);
				RepaintView();
			}
			if (Command(one, CommandStyle.Single, new GUIContent("Replace Next", "Replace this match (Enter in the replace field)"), any, false))
				ReplaceCurrent(property, m, s, matches);
			if (Command(all, CommandStyle.Single, new GUIContent("All", "Replace every match"), any, false))
				ReplaceAll(property, m, s, matches);
		}

		static GUIStyle _countStyle;

		static void StepMatch(State s, int count, int direction)
		{
			if (count == 0) return;
			s.findCurrent = (s.findCurrent + direction + count) % count;
			s.findReveal = true;
			RepaintView();
		}

		/// <summary>
		/// Closes the bar. When the find or replace field had the focus, the code gets it back with the caret
		/// (and selection) where it was before the search, scrolled into view; otherwise the focus stays.
		/// </summary>
		static void CloseFind(State s, SerializedProperty property, bool restore)
		{
			s.findOpen = s.replaceOpen = false;
			if (!restore)
			{
				RepaintView();
				return;
			}
			if (CodeStyles.View == CodeView.Variables)
			{
				s.selectStart = s.varSelect;
				s.selectEnd = s.varCursor;
				GUI.FocusControl("TinyVars_" + FieldKey(property));
				RepaintView();
			}
			else RequestCaret(s, s.cursor, s.select);
		}

		void ReplaceCurrent(SerializedProperty property, Model m, State s, List<Occurrence> matches)
		{
			if (matches.Count == 0) return;
			Occurrence o = matches[Mathf.Clamp(s.findCurrent, 0, matches.Count - 1)];
			// The next match takes the replaced one's index (or the first one, after the last).
			SetCode(property, m,
				m.code.Substring(0, o.codeStart) + s.replaceText + m.code.Substring(o.codeStart + s.findText.Length),
				"Replace");
			if (s.findCurrent >= matches.Count - 1) s.findCurrent = 0;
			s.findReveal = true;
		}

		void ReplaceAll(SerializedProperty property, Model m, State s, List<Occurrence> matches)
		{
			StringBuilder sb = new(m.code);
			for (int i = matches.Count - 1; i >= 0; i--)
				sb.Remove(matches[i].codeStart, s.findText.Length).Insert(matches[i].codeStart, s.replaceText);
			SetCode(property, m, sb.ToString(), "Replace All");
			s.findCurrent = 0;
		}

		/// <summary>
		/// A code change made outside the TextArea, one undo step: undoing it puts the caret back where it was, redoing
		/// it at <paramref name="caret"/> (a code index; -1: the end of the change).
		/// </summary>
		void SetCode(SerializedProperty property, Model m, string code, string undoName, int caret = -1)
		{
			State state = StateOf(property);
			state.burstGroup = -1;
			Undo.IncrementCurrentGroup();
			SerializedProperty codeProp = property.FindPropertyRelative("code");
			codeProp.stringValue = code;
			ShiftBreakpoints(property, m.code, code);
			state.editedHere = true;
			ApplyAndStop(property, m);
			Undo.SetCurrentGroupName(undoName);
			if (caret < 0)
			{
				Diff(m.code, code, out int start, out _, out int inserted);
				caret = start + inserted;
			}

			_caretSteps[Undo.GetCurrentGroup()] = new CaretStep
				{ state = state, beforeCursor = state.cursor, beforeSelect = state.select, afterCursor = ToDisplayIndex(code, caret) };
			Undo.IncrementCurrentGroup();
			GUI.changed = true;
		}

		static void DrawFindMatches(Rect codeRect, Rect view, State state, Model m, RowMap rows, GUIStyle style)
		{
			List<Occurrence> matches = FindMatches(state, m);
			if (matches.Count == 0) return;
			GUIContent content = new(m.display);
			for (int i = 0; i < matches.Count; i++)
			{
				Occurrence o = matches[i];
				float top = rows.Top(o.line);
				if (top + CodeLine * 2 < view.y || top > view.yMax) continue;
				Vector2 a = style.GetCursorPixelPosition(codeRect, content, o.start);
				Vector2 b = style.GetCursorPixelPosition(codeRect, content, o.end);
				float x1 = b.y > a.y + 1 ? codeRect.xMax : b.x;
				EditorGUI.DrawRect(new Rect(a.x, a.y, Mathf.Max(2, x1 - a.x), CodeLine),
					i == state.findCurrent ? CurrentMatchColor : MatchColor);
			}
		}

		// ---- Identifier at the caret ----------------------------------------------------------------
		// The caret in a variable or method name puts a faint box behind every occurrence of the name.

		static Color OccurrenceColor => EditorGUIUtility.isProSkin ? new Color(1, 1, 1, 0.1f) : new Color(0, 0, 0, 0.1f);

		/// <summary>The identifier tokens of the code, with their spans in the display text; measured once per text.</summary>
		static List<Occurrence> IdentifiersOf(State s, Model m)
		{
			if (s.identifiersOf == m.display) return s.identifiers;
			List<Occurrence> list = new();
			DisplayMap map = new(m.code);
			foreach (Token t in Lexer.Tokenize(m.code, new DiagnosticBag()))
			{
				// Every word: names, types and keywords (if, while, wait, true ...) alike.
				if (t.span.Length == 0 || t.span.End > m.code.Length) continue;
				char first = m.code[t.span.Start];
				if (!char.IsLetter(first) && first != '_') continue;
				int start = map.Start(t.span.Start);
				list.Add(new Occurrence
				{
					name = m.code.Substring(t.span.Start, t.span.Length), start = start, end = map.End(t.span.End),
					line = t.span.Line
				});
			}

			s.identifiers = list;
			s.identifiersOf = m.display;
			return list;
		}

		/// <summary>The identifier the caret is in (or at either end of) while the code has focus, into state.CaretName.</summary>
		static void TrackCaretName(State state, Model m, bool focused)
		{
			string name = null;
			if (focused)
				foreach (Occurrence o in IdentifiersOf(state, m))
				{
					if (o.end < state.cursor) continue;
					if (o.start <= state.cursor) name = o.name;
					break;
				}

			if (name != state.caretName)
			{
				state.caretName = name;
				RepaintView();
			}
		}

		/// <summary>
		/// One thin line down each block's indentation, in the depth's own color (CodeStyles.IndentGuideColor), so
		/// what belongs to which block reads at a glance. A guide runs through a block's empty lines and a wrapped
		/// line's later rows; it sits at the left edge of its tab.
		/// </summary>
		static void DrawIndentGuides(Rect codeRect, Rect view, Model m, RowMap rows, GUIStyle style)
		{
			string[] lines = m.code.Split('\n');
			GUIContent ten = new("0000000000");
			float x0 = style.GetCursorPixelPosition(codeRect, ten, 0).x;
			float charWidth = (style.GetCursorPixelPosition(codeRect, ten, 10).x - x0) / 10;
			float tab = charWidth * CodeStyles.TabWidth;
			int next = 0; // the depth of the next line with code, for empty lines
			int[] depth = new int[lines.Length];
			for (int i = lines.Length - 1; i >= 0; i--)
			{
				int tabs = 0;
				while (tabs < lines[i].Length && lines[i][tabs] == '\t') tabs++;
				bool empty = lines[i].Trim().Length == 0;
				depth[i] = empty ? next : tabs;
				if (!empty) next = tabs;
			}

			for (int i = 0; i < lines.Length; i++)
			{
				int d = depth[i];
				// An empty line between two blocks takes the shallower one's depth.
				if (lines[i].Trim().Length == 0 && i > 0) d = Mathf.Min(d, depth[i - 1]);
				if (d == 0) continue;
				float top = rows.Top(i + 1), bottom = rows.Top(i + 2);
				if (bottom < view.y || top > view.yMax) continue;
				for (int k = 1; k <= d; k++)
					EditorGUI.DrawRect(new Rect(Mathf.Round(x0 + (k - 1) * tab + 1), top, 1, bottom - top), CodeStyles.IndentGuideColor(k));
			}
		}

		static void DrawOccurrences(Rect codeRect, Rect view, State state, Model m, RowMap rows, GUIStyle style)
		{
			if (state.caretName == null) return;
			GUIContent content = new(m.display);
			Color color = OccurrenceColor;
			foreach (Occurrence o in IdentifiersOf(state, m))
			{
				if (o.name != state.caretName) continue;
				float top = rows.Top(o.line);
				if (top + CodeLine * 2 < view.y || top > view.yMax) continue; // a wrapped line's later rows count too
				Vector2 a = style.GetCursorPixelPosition(codeRect, content, o.start);
				Vector2 b = style.GetCursorPixelPosition(codeRect, content, o.end);
				// A name split by word wrap is boxed to the end of its first row.
				float x1 = b.y > a.y + 1 ? codeRect.xMax : b.x;
				EditorGUI.DrawRect(new Rect(a.x, a.y, x1 - a.x, CodeLine), color);
			}
		}

		void DrawCodeSquiggles(Rect textRect, Model m, GUIStyle style)
		{
			if (m.result == null) return;
			GUIContent content = new(m.display);
			foreach (Diagnostic d in m.result.Diagnostics)
			{
				int codeStart = Mathf.Clamp(d.Span.Start, 0, m.code.Length);
				int codeEnd = Mathf.Clamp(codeStart + d.Span.Length, codeStart, m.code.Length);
				int start = ToDisplayIndex(m.code, codeStart);
				int lineEnd = m.display.IndexOf('\n', start);
				if (lineEnd < 0) lineEnd = m.display.Length;
				int end = Mathf.Min(ToDisplayIndex(m.code, codeEnd), lineEnd);
				Vector2 a = style.GetCursorPixelPosition(textRect, content, start);
				Vector2 b = style.GetCursorPixelPosition(textRect, content, end);
				// A span that wraps onto the next row is underlined to the end of its first row.
				float x1 = d.Span.Length == 0 || end <= start ? a.x + 8 : b.y > a.y + 1 ? textRect.xMax - 4 : b.x;
				float x0 = d.Span.Length == 0 ? a.x + 1 : a.x;
				Squiggle(x0, Mathf.Max(x1, x0 + 4), a.y + CodeLine - 2,
					d.IsError ? CodeStyles.ErrorColor : CodeStyles.WarningColor);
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
		/// wait seconds: a progress bar with "1.2 / 2 s", draggable while paused to change the time left.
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
				if (field == null)
				{
					field = new GUIStyle(EditorStyles.textField);
					field.onNormal = field.normal;
					field.onHover = field.hover;
					field.onActive = field.active;
					field.onFocused = field.focused;
				}

				return field;
			}
		}

		/// <summary>The height of every value field, whatever the code's line height.</summary>
		const float _fieldHeight = 18;

		static Rect CellRect(float x, float width, float lineTop, float lineH)
		{
			// Always FieldHeight tall, centered on the text (as the earlier line-high field was), on whole pixels.
			float top = Mathf.Round(lineTop + (lineH - _fieldHeight) / 2 + (_rowNudge + 0.5f));
			float bottom = top + _fieldHeight;
			if (top < 0) top = 0;
			return new Rect(x, top, width, bottom - top);
		}

		/// <summary>The progress bars' height, centred in their cell.</summary>
		const float _progressBarHeight = 14;

		static GUIStyle _percent;

		/// <summary>
		/// A progress bar: the done part in the state colour (yellow paused, blue running), the rest in a
		/// darker shade of it, and the percentage in the middle.
		/// </summary>
		static void DrawProgressBar(Rect cell, float progress, bool paused, string tooltip = null)
		{
			progress = Mathf.Clamp01(float.IsNaN(progress) ? 0 : progress);
			Rect bar = new(cell.x, Mathf.Round(cell.y + (cell.height - _progressBarHeight) / 2), cell.width,
				_progressBarHeight);
			if (Event.current.type == EventType.Repaint)
			{
				Color tint = CodeStyles.StateTint(paused);
				Color back = CodeStyles.BoxBackground;
				EditorGUI.DrawRect(bar, Color.Lerp(back, tint, 0.2f));
				EditorGUI.DrawRect(new Rect(bar.x, bar.y, Mathf.Round(bar.width * progress), bar.height),
					Color.Lerp(back, tint, 0.6f));
			}

			if (_percent == null)
			{
				_percent = new GUIStyle(EditorStyles.miniLabel)
					{ alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0) };
				_percent.normal.textColor = EditorGUIUtility.isProSkin ? Color.white : new Color(0.1f, 0.1f, 0.1f);
			}

			GUI.Label(bar, new GUIContent(Mathf.FloorToInt(progress * 100 + 1e-4f) + "%", tooltip), _percent);
		}

		/// <summary>
		/// A wait's bar, on its line: wait seconds (draggable while paused, to change the time left) and a
		/// C# coroutine that reports its progress. The other waits (Frame, until, all, any) have no bar.
		/// </summary>
		void DrawWaitCell(Rect cell, Model m, TinyWait wait)
		{
			if (!(wait is SecondsWait) && !(wait is CoroutineWait)) return;
			bool paused = !m.Running;
			DrawProgressBar(cell, wait.Progress, paused, wait.Text);

			if (!paused || !(wait is SecondsWait seconds)) return;
			int id = GUIUtility.GetControlID(FocusType.Passive, cell);
			Event e = Event.current;
			EditorGUIUtility.AddCursorRect(cell, MouseCursor.SlideArrow);
			switch (e.GetTypeForControl(id))
			{
				case EventType.MouseDown when e.button == 0 && cell.Contains(e.mousePosition):
					GUIUtility.hotControl = id;
					SetElapsed(cell, seconds, e.mousePosition.x);
					e.Use();
					break;
				case EventType.MouseDrag when GUIUtility.hotControl == id:
					SetElapsed(cell, seconds, e.mousePosition.x);
					e.Use();
					break;
				case EventType.MouseUp when GUIUtility.hotControl == id:
					GUIUtility.hotControl = 0;
					e.Use();
					break;
			}
		}

		static void SetElapsed(Rect cell, SecondsWait wait, float mouseX)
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
			if (m.run == null || !(m.run.TryGetShownValue(symbol, out value) || m.run.TryGetSlot(symbol, out value)))
				value = RuntimeValues.Default(type);

			if (type.kind == TypeKind.Task)
			{
				// A running task whose block sets 'prog': that, as a bar. Otherwise (finished, no 'prog',
				// or not forked yet) the cell stays empty.
				if (value is ForkTask fork && fork.UsesProgress && fork.IsRunning)
					DrawProgressBar(cell, fork.Progress, !m.Running, fork.StatusText);
				return;
			}

			if (type.kind == TypeKind.Reference)
			{
				ObjectPickerField.Draw(cell, value as Object, type.hostType as Type ?? typeof(Object), true, picked =>
				{
					try { RunOf(m)?.SetValue(symbol, picked); }
					catch (ArgumentException)
					{
						Debug.LogWarning($"TinyLang: {(picked != null ? picked.name : "none")} is not {type.name}");
					}
				});
				return;
			}

			if (type.IsCollection)
			{
				DrawCollectionCell(cell, m, symbol, value, type);
				return;
			}

			if (type.kind == TypeKind.Pair)
			{
				using (new EditorGUI.DisabledScope(true))
					EditorGUI.TextField(cell, ValueText.Of(value, type));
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
			Rect label = new(cell.x, cell.y, cell.width - buttonWidth, cell.height);
			Rect button = new(label.xMax, cell.y, buttonWidth, cell.height);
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
			const float _rowHeight = 20, _pad = 4, _buttonWidth = 20, _gap = 2, _indexWidth = 28, _width = 280;
			const int _maxRows = 15;

			/// <summary>The space between the items and the row that adds a new one.</summary>
			const float _addGap = 6;

			readonly object _collection;
			readonly TinyType _type;
			Vector2 _scroll;
			object _newItem, _newValue;

			/// <summary>An item was just added: the new-item field takes the keyboard again.</summary>
			bool _focusNew;

			const string _newItemControl = "TinyLang.NewItem";

			public CollectionPopup(object collection, TinyType type)
			{
				_collection = collection;
				_type = type;
				_newItem = RuntimeValues.Default(type.kind == TypeKind.Map ? type.KeyType : type.ElementType);
				_newValue = RuntimeValues.Default(type.ElementType);
			}

			int ShownRows => Mathf.Min(_maxRows, Collections.Count(_collection));

			public override Vector2 GetWindowSize() => new(_width, _pad * 2 + _addGap + _rowHeight * (ShownRows + 2));

			public override void OnGUI(Rect rect)
			{
				bool map = _type.kind == TypeKind.Map, list = _type.kind == TypeKind.List;
				object[] items = Collections.Snapshot(_collection, map), values = new object[items.Length];
				if (map)
					for (int i = 0; i < items.Length; i++)
					{
						values[i] = ((ITinyPair)items[i]).Value;
						items[i] = ((ITinyPair)items[i]).Key;
					}
				TinyType itemType = map ? _type.KeyType : _type.ElementType;
				float width = rect.width - _pad * 2;
				GUI.Label(new Rect(_pad, _pad, width, _rowHeight), _type.name, EditorStyles.boldLabel);

				Action change = null;
				Rect view = new(_pad, _pad + _rowHeight, width, _rowHeight * ShownRows);
				bool scrolls = items.Length > _maxRows;
				float rowWidth = scrolls ? width - GUI.skin.verticalScrollbar.fixedWidth - _gap : width;
				_scroll = GUI.BeginScrollView(view, _scroll, new Rect(0, 0, rowWidth, _rowHeight * items.Length));
				for (int i = 0; i < items.Length; i++)
				{
					int at = i;
					object item = items[i];
					Rect[] cols = Columns(new Rect(0, i * _rowHeight, rowWidth, _rowHeight), list ? -1 : map ? 2 : 1);
					if (list) GUI.Label(cols[0], i.ToString());
					else if (Edit(cols[0], itemType, item, out object edited) && !Has(edited))
					{
						if (map)
							change = () =>
							{
								Call("Remove", item);
								((System.Collections.IDictionary)_collection)[edited] = values[at];
							};
						else
							change = () =>
							{
								Call("Remove", item);
								Call("Add", edited);
							};
					}

					if (list && Edit(cols[1], itemType, item, out object li))
						change = () => Collections.Set(_collection, at, li, _type, default);
					if (map && Edit(cols[1], _type.ElementType, values[i], out object v))
						change = () => Collections.Set(_collection, item, v, _type, default);
					if (GUI.Button(cols[cols.Length - 1], "×", EditorStyles.miniButton))
						change = () => Call(list ? "RemoveAt" : "Remove", list ? at : item);
				}

				GUI.EndScrollView();

				Rect[] add = Columns(new Rect(_pad, view.yMax + _addGap, width, _rowHeight), list ? 0 : map ? 2 : 1);
				GUI.SetNextControlName(_newItemControl);
				if (!list && EditNew(add[0], itemType, _newItem, out object ni)) _newItem = ni;
				if (map && EditNew(add[1], _type.ElementType, _newValue, out object nv)) _newValue = nv;
				if (_focusNew && !list)
				{
					EditorGUI.FocusTextInControl(_newItemControl);
					_focusNew = false;
				}

				bool there = !list && Has(_newItem);
				using (new EditorGUI.DisabledScope(there))
					if (GUI.Button(add[add.Length - 1], new GUIContent("+", there ? "Already there" : "Add"),
						    EditorStyles.miniButton))
						change = () =>
						{
							if (list) Call("Add", RuntimeValues.Default(itemType));
							else if (map) ((System.Collections.IDictionary)_collection)[_newItem] = _newValue;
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
				Rect button = new(row.xMax - _buttonWidth, row.y + 1, _buttonWidth, _rowHeight - 2);
				float x = row.x, rest = button.x - _gap - x;

				Rect Cell(float w)
				{
					Rect r = new(x, row.y + 1, w, _rowHeight - 2);
					x += w + _gap;
					return r;
				}

				switch (fields)
				{
					case -1: return [Cell(_indexWidth), Cell(rest - _indexWidth - _gap), button];
					case 1: return [Cell(rest), button];
					case 2: return [Cell((rest - _gap) / 2), Cell((rest - _gap) / 2), button];
					default: return [button];
				}
			}

			bool Has(object item) =>
				(bool)Collections.Call(_type.FindMethods(_type.kind == TypeKind.Map ? "ContainsKey" : "Contains")[0],
					[_collection, item], default);

			void Call(string method, object arg) =>
				Collections.Call(_type.FindMethods(method)[0], [_collection, arg], default);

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
		static bool DrawField(Rect cell, TinyType type, object value, string text, bool editable, bool grayed,
			out object edited, bool delayed = true)
		{
			edited = value;
			bool typed = value != null && type != null && (type.kind == TypeKind.Int || type.kind == TypeKind.Float ||
			                                               type.kind == TypeKind.Bool || type.kind == TypeKind.String ||
			                                               type.kind == TypeKind.Enum ||
			                                               TinyUnityScript.NumericConstructor(type, -1) != null);
			if (!editable && !grayed)
			{
				// Read-only during a run: looks like the field, but can't be changed (only grayed when no run is active).
				bool isBool = typed && type.kind == TypeKind.Bool;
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
			switch (type.kind)
			{
				case TypeKind.Int:
					edited = delayed
						? EditorGUI.DelayedIntField(cell, (int)value)
						: EditorGUI.IntField(cell, (int)value); break;
				case TypeKind.Float:
					edited = delayed
						? EditorGUI.DelayedFloatField(cell, (float)value)
						: EditorGUI.FloatField(cell, (float)value); break;
				case TypeKind.Bool:
				{
					// A toggle button that looks like an input field, reading true / false.
					bool b = (bool)value;
					edited = GUI.Toggle(cell, b, b ? "true" : "false", BoolFieldStyle);
					break;
				}
				case TypeKind.String:
					edited = delayed
						? EditorGUI.DelayedTextField(cell, (string)value ?? "")
						: EditorGUI.TextField(cell, (string)value ?? ""); break;
				case TypeKind.Enum:
				{
					int picked = EditorGUI.Popup(cell, Array.IndexOf(type.enumValues, value), type.EnumNames);
					if (picked >= 0) edited = type.enumValues[picked];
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
			if (ctor == null || !(ctor.hostData is HostFunction make)) return false;
			object[] args = new object[parts.Length];
			for (int i = 0; i < parts.Length; i++)
			{
				if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float f))
					return false;
				if (ctor.parameters[i] == TinyType.@int)
				{
					if (f != (int)f) return false;
					args[i] = (int)f;
				}
				else args[i] = f;
			}

			try { value = make.Invoke(args); }
			catch (Exception) { return false; }

			return value != null;
		}

		// ---- link --------------------------------------------------------------------------

		void DrawRefCell(Rect cell, SerializedProperty property, Model m, VariableSymbol symbol)
		{
			if (symbol.type.IsCollection)
			{
				DrawRefCollectionCell(cell, property, m, symbol);
				return;
			}

			SerializedProperty list = property.FindPropertyRelative("refs");
			int index = FindRef(list, symbol.name);
			Object current = index >= 0
				? list.GetArrayElementAtIndex(index).FindPropertyRelative("value").objectReferenceValue
				: null;
			SerializedObject serializedObject = property.serializedObject;
			string listPath = list.propertyPath;
			DrawObjectField(cell, property, SharedState.LinkType(symbol), current, picked =>
			{
				// The picker's dropdown calls back after this GUI pass: find the list again.
				serializedObject.Update();
				SerializedProperty list = serializedObject.FindProperty(listPath);
				int i = FindRef(list, symbol.name);
				if (i < 0)
				{
					i = list.arraySize;
					list.InsertArrayElementAtIndex(i);
					list.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue = symbol.name;
				}

				SerializedProperty entry = list.GetArrayElementAtIndex(i);
				entry.FindPropertyRelative("value").objectReferenceValue = picked;
				entry.FindPropertyRelative("typeName").stringValue = symbol.type.name;
				serializedObject.ApplyModifiedProperties();
				// A run in progress (or ended, until Reset) uses the new object from now on; the refs keep it.
				if (m.run != null)
				{
					try { m.run.SetRef(symbol, picked); }
					catch (ArgumentException) { }
				}
			});
		}

		/// <summary>A link List, Set or Map: its item count, and a dropdown at the end that lists its objects to pick.</summary>
		static void DrawRefCollectionCell(Rect cell, SerializedProperty property, Model m, VariableSymbol symbol)
		{
			const float buttonWidth = 18;
			SerializedProperty list = property.FindPropertyRelative("refs");
			int index = FindRef(list, symbol.name);
			int count = index >= 0 ? list.GetArrayElementAtIndex(index).FindPropertyRelative("items").arraySize : 0;
			Rect label = new(cell.x, cell.y, cell.width - buttonWidth, cell.height);
			Rect button = new(label.xMax, cell.y, buttonWidth, cell.height);
			using (new EditorGUI.DisabledScope(true))
				EditorGUI.TextField(label, count == 0 ? "empty" : count == 1 ? "1 item" : count + " items");
			if (GUI.Button(button, "▾", EditorStyles.miniButton))
				PopupWindow.Show(button,
					new RefCollectionPopup(property.serializedObject, list.propertyPath, symbol, m.run,
						m.field.Script.Language));
		}

		/// <summary>
		/// The objects of a link List, Set or Map, saved with the field: an object field per item (a Map's
		/// key in front of it), × to remove one, + to add an empty one (a Map's new key is set up first).
		/// A run in progress uses the new items from now on.
		/// </summary>
		sealed class RefCollectionPopup : PopupWindowContent
		{
			const float _rowHeight = 20, _pad = 4, _buttonWidth = 20, _gap = 2, _indexWidth = 28, _width = 320;
			const int _maxRows = 15;
			const float _addGap = 6;
			readonly SerializedObject _object;
			readonly string _listPath;
			readonly VariableSymbol _symbol;
			readonly Execution _run;
			readonly TinyLang _language;
			readonly bool _allowSceneObjects;
			Vector2 _scroll;
			object _newKey;

			public RefCollectionPopup(SerializedObject serializedObject, string listPath, VariableSymbol symbol,
				Execution run, TinyLang language)
			{
				_language = language;
				_object = serializedObject;
				_listPath = listPath;
				_symbol = symbol;
				_run = run;
				_allowSceneObjects = !EditorUtility.IsPersistent(serializedObject.targetObject);
				if (IsMap) _newKey = RuntimeValues.Default(symbol.type.KeyType);
			}

			TinyType RefType => _symbol.type;
			bool IsMap => RefType.kind == TypeKind.Map;

			/// <summary>The field's entry for the variable, or null (with <paramref name="create"/>, a new one).</summary>
			SerializedProperty Entry(bool create = false)
			{
				SerializedProperty list = _object.FindProperty(_listPath);
				int i = FindRef(list, _symbol.name);
				if (i < 0 && create)
				{
					i = list.arraySize;
					list.InsertArrayElementAtIndex(i);
					SerializedProperty made = list.GetArrayElementAtIndex(i);
					made.FindPropertyRelative("name").stringValue = _symbol.name;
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
				return new Vector2(_width, _pad * 2 + _addGap + _rowHeight * (Mathf.Min(_maxRows, Count) + 2));
			}

			/// <summary>Changes the entry (the object picker calls back after the GUI pass, so it is found again), saves, and gives a run the new collection.</summary>
			void Change(Action<SerializedProperty, SerializedProperty> change)
			{
				_object.Update();
				SerializedProperty entry = Entry(true);
				entry.FindPropertyRelative("typeName").stringValue = RefType.name;
				SerializedProperty items = entry.FindPropertyRelative("items"),
					keys = entry.FindPropertyRelative("keys");
				keys.arraySize = IsMap ? items.arraySize : 0;
				change(items, keys);
				_object.ApplyModifiedProperties();
				if (_run != null)
				{
					TinyRef built = new();
					for (int i = 0; i < items.arraySize; i++)
						built.items.Add(items.GetArrayElementAtIndex(i).objectReferenceValue);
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
					if (keys.GetArrayElementAtIndex(i).stringValue == key)
						return true;
				return false;
			}

			public override void OnGUI(Rect rect)
			{
				_object.Update();
				SerializedProperty entry = Entry();
				SerializedProperty items = entry?.FindPropertyRelative("items"),
					keys = entry?.FindPropertyRelative("keys");
				int count = items?.arraySize ?? 0;
				float width = rect.width - _pad * 2;
				GUI.Label(new Rect(_pad, _pad, width, _rowHeight), RefType.name, EditorStyles.boldLabel);

				Type objectType = SharedState.LinkType(_symbol) ?? typeof(Object);
				Rect view = new(_pad, _pad + _rowHeight, width, _rowHeight * Mathf.Min(_maxRows, count));
				float rowWidth = count > _maxRows ? width - GUI.skin.verticalScrollbar.fixedWidth - _gap : width;
				_scroll = GUI.BeginScrollView(view, _scroll, new Rect(0, 0, rowWidth, _rowHeight * count));
				for (int i = 0; i < count; i++)
				{
					int at = i;
					Rect row = new(0, i * _rowHeight, rowWidth, _rowHeight);
					Rect button = new(row.xMax - _buttonWidth, row.y + 1, _buttonWidth, _rowHeight - 2);
					float x = row.x;
					if (RefType.kind == TypeKind.List)
					{
						GUI.Label(new Rect(x, row.y + 1, _indexWidth, _rowHeight - 2), i.ToString());
						x += _indexWidth + _gap;
					}
					else if (IsMap)
					{
						float keyWidth = (button.x - _gap - x - _gap) / 2;
						string keyText = i < keys.arraySize ? keys.GetArrayElementAtIndex(i).stringValue : "";
						object key = Collections.KeyFromText(RefType.KeyType, keyText);
						if (TryEditValue(new Rect(x, row.y + 1, keyWidth, _rowHeight - 2), RefType.KeyType, key,
							    out object edited))
						{
							string text = Collections.KeyToText(RefType.KeyType, edited);
							if (!HasKey(keys, text)) Change((_, k) => k.GetArrayElementAtIndex(at).stringValue = text);
						}

						x += keyWidth + _gap;
					}

					Object current = items.GetArrayElementAtIndex(i).objectReferenceValue;
					ObjectPickerField.Draw(new Rect(x, row.y + 1, button.x - _gap - x, _rowHeight - 2), current,
						objectType, _allowSceneObjects,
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

				Rect add = new(_pad, view.yMax + _addGap, width, _rowHeight);
				Rect addButton = new(add.xMax - _buttonWidth, add.y + 1, _buttonWidth, _rowHeight - 2);
				string newKey = null;
				if (IsMap)
				{
					if (TryEditValue(new Rect(add.x, add.y + 1, (addButton.x - _gap - add.x - _gap) / 2, _rowHeight - 2),
						    RefType.KeyType, _newKey, out object nk, false))
						_newKey = nk;
					newKey = Collections.KeyToText(RefType.KeyType, _newKey);
				}

				bool there = newKey != null && keys != null && HasKey(keys, newKey);
				using (new EditorGUI.DisabledScope(there))
					if (GUI.Button(addButton, new GUIContent("+", there ? "Already there" : "Add"),
						    EditorStyles.miniButton))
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
				if (list.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue == name)
					return i;
			return -1;
		}

		/// <summary>
		/// An Object field that only accepts objects of the link's type (an interface: a component or asset implementing it;
		/// for a state, the interface that allows what the code does with it), and its picker lists only those.
		/// </summary>
		static void DrawObjectField(Rect cell, SerializedProperty property, Type objectType, Object current,
			Action<Object> set) =>
			ObjectPickerField.Draw(cell, current, objectType ?? typeof(Object),
				!EditorUtility.IsPersistent(property.serializedObject.targetObject), set);

		/// <summary>
		/// Keeps the link objects attached to their lines while code is edited in this drawer: a ref
		/// renamed in place (same type, same position) keeps its object, and deleting a ref's line
		/// removes its object (with Undo). Edits made elsewhere never delete anything: they leave orphans.
		/// </summary>
		void MaintainRefs(SerializedProperty property, Model m)
		{
			if (m.result == null || !m.result.Success) return;
			State state = StateOf(property);
			List<KeyValuePair<string, string>> current = m.result.Refs.Select(v => new KeyValuePair<string, string>(v.name, v.type.name)).ToList();
			SerializedProperty list = property.FindPropertyRelative("refs");
			bool dirty = false;

			if (state.editedHere && state.lastRefs != null)
			{
				HashSet<string> removed =
					new(state.lastRefs.Select(r => r.Key).Where(n => current.All(c => c.Key != n)));
				for (int i = 0; i < current.Count; i++)
				{
					string name = current[i].Key;
					if (state.lastRefs.Any(r => r.Key == name) || FindRef(list, name) >= 0) continue;
					if (i >= state.lastRefs.Count) continue;
					KeyValuePair<string, string> old = state.lastRefs[i];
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

			state.editedHere = false;

			foreach (KeyValuePair<string, string> r in current)
			{
				int index = FindRef(list, r.Key);
				if (index < 0) continue;
				SerializedProperty typeProp = list.GetArrayElementAtIndex(index).FindPropertyRelative("typeName");
				if (typeProp.stringValue == r.Value) continue;
				typeProp.stringValue = r.Value;
				dirty = true;
			}

			state.lastRefs = current;
			if (dirty) property.serializedObject.ApplyModifiedProperties();
		}

		// ---- Panel -------------------------------------------------------------------

		void DrawPanel(Rect r, SerializedProperty property, Model m)
		{
			if (m.panel.Count == 0) return;
			float y = r.y + _spacing;
			float messages = MessageBoxHeight(m);
			if (messages > 0)
			{
				DrawMessages(new Rect(r.x, y, r.width, messages), m);
				y += messages + _spacing;
			}

			// Orphaned link entries keep their own rows, with the Select / Restore / Delete buttons.
			GUIStyle style = new(EditorStyles.label) { clipping = TextClipping.Clip };
			style.normal.textColor = CodeStyles.WarningColor;
			foreach (PanelItem item in m.panel)
			{
				if (item.kind != ItemKind.Orphan) continue;
				Rect row = new(r.x, y, r.width, Line);
				const float buttons = 3 * 24;
				GUI.Label(new Rect(row.x, row.y, row.width - buttons, row.height), new GUIContent(item.text, item.text),
					style);
				DrawOrphanButtons(new Rect(row.xMax - buttons, row.y, buttons, row.height), property, m, item.orphanIndex);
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
			StringBuilder plain = new();
			StringBuilder rich = new();
			int errors = m.panel.Count(i => Shown(i, errorsOnly) && i.kind == ItemKind.Error);
			int warnings = MessageCount(m, errorsOnly) - errors;
			float left = 0;
			if (errors + warnings > 1)
			{
				const float arrow = 14;
				bool open = EditorGUI.Foldout(new Rect(r.x + 2, r.y + _pad, arrow, CodeStyles.MessageLineHeight),
					!MessagesCollapsed, GUIContent.none, true);
				if (open == MessagesCollapsed) MessagesCollapsed = !open;
				left = arrow;
			}

			if (errors + warnings > 1 && MessagesCollapsed)
			{
				CountIssues(errors, "error", CodeStyles.ErrorColor);
				CountIssues(warnings, "warning", CodeStyles.WarningColor);
				
				void CountIssues(int n, string noun, Color color)
				{
					if (n == 0) return;
					string s = n + " " + noun + (n == 1 ? "" : "s");
					if (plain.Length > 0)
					{
						plain.Append(", ");
						rich.Append(", ");
					}

					plain.Append(s);
					rich.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(color)).Append('>').Append(s)
						.Append("</color>");
				}
			}
			else
				foreach (PanelItem item in m.panel)
				{
					if (!Shown(item, errorsOnly)) continue;
					if (plain.Length > 0)
					{
						plain.Append('\n');
						rich.Append('\n');
					}

					plain.Append(item.text);
					string color = "#" + ColorUtility.ToHtmlStringRGB(item.kind == ItemKind.Error
						? CodeStyles.ErrorColor
						: CodeStyles.WarningColor);
					rich.Append("<color=").Append(color).Append("><noparse>").Append(item.text)
						.Append("</noparse></color>");
				}

			Rect text = new(r.x + _pad + left, r.y + _pad, r.width - _pad * 2 - left, r.height - _pad * 2);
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
				if (GUI.Button(new Rect(r.x, r.y, 22, r.height), new GUIContent("→", "Select the stored object")))
				{
					EditorGUIUtility.PingObject(value);
					Selection.activeObject = value;
				}
			}

			using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(typeName)))
			{
				if (GUI.Button(new Rect(r.x + 24, r.y, 22, r.height),
					    new GUIContent("⇑", $"Restore: insert 'link {typeName} {name}' as the first line")))
				{
					SerializedProperty codeProp = property.FindPropertyRelative("code");
					codeProp.stringValue = $"link {typeName} {name}\n" + codeProp.stringValue;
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