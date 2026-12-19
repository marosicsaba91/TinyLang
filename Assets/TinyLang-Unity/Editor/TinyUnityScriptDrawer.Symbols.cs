using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Tiny.Compiler;
using UnityEditor;
using UnityEngine;

namespace Tiny.Editor
{
	// The code box's commands on a name: the right-click menu, Rename, Go to declaration and the info box.
	public sealed partial class TinyUnityScriptDrawer
	{
		/// <summary>Per field: the names of the last checked code, and what the code box knows of itself this pass.</summary>
		sealed class SymbolState
		{
			public CompileResult indexOf;
			public SymbolIndex index;

			// The code box's text rect, style and where its group is on screen (set each pass, before the TextArea).
			public Rect codeRect, visible;
			public GUIStyle style;
			public Vector2 screenOffset;
			public string controlName;

			// A command picked in the right-click menu, run in the next pass at that code index.
			public TinyCommand? pending;
			public int pendingAt;

			// Rename: the new name for the variable declared at renameAt, applied in the next pass.
			public string renameTo;
			public int renameAt;

			// The info box: its text and the screen rect of its word; shown by a key (until the next key or
			// click) or by the mouse resting on a word (until it leaves).
			public string info;
			public Rect infoAnchor;
			public bool infoByHover;
			public int hoverStart = -1;
			public double hoverSince;
		}

		static readonly Dictionary<string, SymbolState> _symbolStates = new();

		static SymbolState SymbolsOf(SerializedProperty p)
		{
			string key = FieldKey(p);
			if (!_symbolStates.TryGetValue(key, out SymbolState s)) _symbolStates[key] = s = new SymbolState();
			return s;
		}

		static LanguageSchema SchemaOf(Model m)
		{
			try { return m.field.Script.Language.Schema; }
			catch (Exception) { return null; }
		}

		static SymbolIndex IndexOf(SymbolState s, Model m)
		{
			if (m.result == null) return null;
			if (s.indexOf != m.result)
			{
				LanguageSchema schema = SchemaOf(m);
				s.index = schema == null ? null : SymbolIndex.Build(m.result.Script, schema);
				s.indexOf = m.result;
			}

			return s.index;
		}

		static int CodeIndex(string display, int displayIndex) =>
			FromDisplay(display.Substring(0, Mathf.Clamp(displayIndex, 0, display.Length))).Length;

		/// <summary>
		/// The code box's part, inside its group and before the TextArea: the right-click menu, a picked command or
		/// rename to run, and the mouse resting on a word.
		/// </summary>
		void SymbolsBeforeText(SerializedProperty property, Model m, State state, Rect codeRect, Rect visible,
			GUIStyle style, string controlName)
		{
			if (!InEditorView) return;
			SymbolState s = SymbolsOf(property);
			s.codeRect = codeRect;
			s.visible = visible;
			s.style = style;
			s.screenOffset = GUIUtility.GUIToScreenPoint(Vector2.zero);
			s.controlName = controlName;
			Event e = Event.current;

			if (s.renameTo != null)
			{
				string name = s.renameTo;
				s.renameTo = null;
				ApplyRename(property, m, state, s, name);
			}

			if (s.pending is TinyCommand pending)
			{
				s.pending = null;
				RunAt(pending, property, m, state, s.pendingAt);
			}

			if (e.type == EventType.MouseDown && e.button == 1 && codeRect.Contains(e.mousePosition))
			{
				int at = CodeIndex(m.display, style.GetCursorStringIndex(codeRect, new GUIContent(m.display), e.mousePosition));
				e.Use();
				ShowMenu(m, s, at);
			}

			// A key or a click closes the info box; one shown by the mouse comes back only on another word.
			if (e.type is EventType.KeyDown or EventType.MouseDown)
			{
				s.info = null;
				s.hoverSince = double.MaxValue;
			}

			TrackHover(m, s);
		}

		void ShowMenu(Model m, SymbolState s, int at)
		{
			SymbolReference r = IndexOf(s, m)?.At(at);
			GenericMenu menu = new();

			void Item(string text, TinyCommand c, bool enabled)
			{
				// The shortcut is only shown: in a menu path GenericMenu would take it as a hotkey of its own.
				GUIContent content = new(text + "   " + TinyShortcuts.Text(c));
				if (enabled)
					menu.AddItem(content, false, () =>
					{
						s.pending = c;
						s.pendingAt = at;
						RepaintView();
					});
				else menu.AddDisabledItem(content);
			}

			bool variable = r?.Symbol is VariableSymbol { kind: not VariableKind.Progress };
			Item("Rename…", TinyCommand.Rename, variable);
			if (r == null || r.Symbol is VariableSymbol) Item("Go to declaration", TinyCommand.GoToDeclaration, variable);
			else Item("Go to registration", TinyCommand.GoToDeclaration, true);
			Item("Info", TinyCommand.Info, r != null || DiagnosticsAt(m, at, at).Any());
			menu.AddSeparator("");
			Item("Format code", TinyCommand.Format, true);
			menu.ShowAsContext();
		}

		/// <summary>A command on the name at a code index (the caret, or where the menu was opened).</summary>
		void RunAt(TinyCommand command, SerializedProperty property, Model m, State state, int at)
		{
			SymbolState s = SymbolsOf(property);
			SymbolReference r = IndexOf(s, m)?.At(at);
			switch (command)
			{
				case TinyCommand.Rename when r?.Symbol is VariableSymbol { kind: not VariableKind.Progress } v:
					LanguageSchema schema = SchemaOf(m);
					SymbolIndex index = s.index;
					string code = m.code;
					int declaration = index.DeclarationOf(v)?.Span.Start ?? r.Span.Start;
					PopupWindow.Show(WordRect(s, m, r.Span.Start, r.Span.End),
						new RenamePopup(v.name, name => RenameError(code, schema, index, v, name), name =>
						{
							s.renameTo = name;
							s.renameAt = declaration;
							UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
						}));
					break;
				case TinyCommand.GoToDeclaration when r?.Symbol is VariableSymbol v:
					if (s.index.DeclarationOf(v) is SymbolReference d) Select(state, m.code, d.Span.Start, d.Span.End);
					break;
				case TinyCommand.GoToDeclaration when r != null:
					string missing = GoToRegistration(r.Symbol, m.field.Script.LanguageType);
					if (missing != null) ShowNote(m, s, r, missing);
					break;
				case TinyCommand.Info:
					ShowInfo(m, s, r, at, false);
					break;
				case TinyCommand.Format:
					RunCommand(command, property, m, state, true);
					break;
			}
		}

		/// <summary>Selects code[start, end) in the code box and gives it the focus; the box scrolls to the caret.</summary>
		static void Select(State state, string code, int start, int end) =>
			RequestCaret(state, ToDisplayIndex(code, end), ToDisplayIndex(code, start));

		/// <summary>The rect of code[start, end) in the code box's group (one row: the row of its start).</summary>
		static Rect WordRect(SymbolState s, Model m, int start, int end)
		{
			GUIContent content = new(m.display);
			float lineH = CodeLine;
			float y0 = s.style.GetCursorPixelPosition(s.codeRect, content, 0).y;
			Vector2 a = s.style.GetCursorPixelPosition(s.codeRect, content, ToDisplayIndex(m.code, start));
			Vector2 b = s.style.GetCursorPixelPosition(s.codeRect, content, ToDisplayIndex(m.code, end));
			float top = s.codeRect.y + Mathf.Round((a.y - y0) / lineH) * lineH;
			return new Rect(a.x, top, Mathf.Max(4, b.y == a.y ? b.x - a.x : 4), lineH);
		}

		// ---- Go to registration ---------------------------------------------------------------

		/// <summary>
		/// Opens the C# line that registers the symbol (b.AddFunction("Push", …), b.AddValueType&lt;Vector2&gt;() …),
		/// looked for in the language's own file first, then in every other script outside Tests folders. Returns why
		/// it can't (null: opened).
		/// </summary>
		static string GoToRegistration(object symbol, Type language)
		{
			if (symbol is IReadOnlyList<FunctionSymbol> { Count: > 0 } list) symbol = list[0];
			string Named(string methods, string name) =>
				@"\bAdd(" + methods + @")\s*(<[^(]*>)?\s*\(\s*""" + Regex.Escape(name) + "\"";
			string Typed(TinyType t) => @"\bAdd\w*\s*<\s*([\w.]+\.)?" + Regex.Escape(TypeName(t)) + @"\s*>";
			string TypeName(TinyType t) => t.hostType is Type host ? host.Name : t.name;

			string pattern;
			string[] hints = Array.Empty<string>();
			switch (symbol)
			{
				case FunctionSymbol { isIntrinsic: true } f:
					return $"'{f.name}' is built into TinyLang";
				case FunctionSymbol f:
					pattern = Named("Function|Coroutine|Method", f.name);
					hints = f.parameters.Select(TypeName).ToArray();
					break;
				case GlobalSymbol g:
					pattern = Named("Global", g.name);
					break;
				case PropertySymbol { getter: { isIntrinsic: true } } p:
					return $"'{p.name}' is built into TinyLang";
				case PropertySymbol p:
					pattern = Named("Property", p.name);
					hints = p.getter.parameters.Select(TypeName).ToArray();
					break;
				case ConstructorSymbol c:
					pattern = Typed(c.type);
					break;
				case TinyType { hostType: Type } t:
					pattern = Typed(t);
					break;
				default:
					return $"'{(symbol is TinyType bt ? bt.name : symbol)}' is built into TinyLang";
			}

			Regex regex = new(pattern);
			string ownPath = AssetDatabase.FindAssets("t:MonoScript " + language.Name)
				.Select(AssetDatabase.GUIDToAssetPath)
				.FirstOrDefault(path => AssetDatabase.LoadAssetAtPath<MonoScript>(path)?.GetClass() == language);
			IEnumerable<string> files = Directory.GetFiles("Assets", "*.cs", SearchOption.AllDirectories)
				.Select(f => f.Replace('\\', '/'))
				.Where(f => f != ownPath && !f.Contains("/Tests/"));
			if (ownPath != null) files = files.Prepend(ownPath);

			foreach (string file in files)
			{
				string[] lines = File.ReadAllLines(file);
				int best = -1, bestScore = -1;
				for (int i = 0; i < lines.Length; i++)
				{
					if (!regex.IsMatch(lines[i])) continue;
					int score = hints.Count(h => lines[i].Contains(h));
					if (score <= bestScore) continue;
					best = i;
					bestScore = score;
				}

				if (best < 0) continue;
				AssetDatabase.OpenAsset(AssetDatabase.LoadAssetAtPath<MonoScript>(file), best + 1);
				return null;
			}

			return "No registration found for '" + (symbol is TinyType tt ? tt.name : symbol.ToString()) + "'";
		}

		/// <summary>A note in the info box at a name, until the next key or click.</summary>
		static void ShowNote(Model m, SymbolState s, SymbolReference r, string note)
		{
			Rect word = WordRect(s, m, r.Span.Start, r.Span.End);
			s.info = Escape(note);
			s.infoByHover = false;
			s.infoAnchor = new Rect(word.position + s.screenOffset, word.size);
			RepaintView();
		}

		// ---- Rename -----------------------------------------------------------------------------

		static string Renamed(string code, SymbolIndex index, VariableSymbol v, string name)
		{
			StringBuilder sb = new(code);
			foreach (SymbolReference r in index.ReferencesTo(v).OrderByDescending(r => r.Span.Start))
				sb.Remove(r.Span.Start, r.Span.Length).Insert(r.Span.Start, name);
			return sb.ToString();
		}

		/// <summary>Why the variable can't take the name (null: it can): not a name, or the code would get an error it doesn't have.</summary>
		static string RenameError(string code, LanguageSchema schema, SymbolIndex index, VariableSymbol v, string name)
		{
			List<Token> tokens = Lexer.Tokenize(name, new DiagnosticBag());
			if (tokens.Count != 2 || tokens[0].kind != TokenKind.Identifier || tokens[0].text != name)
				return $"'{name}' is not a name";
			if (name == v.name) return null;
			HashSet<string> before = new(TinyCompiler.Compile(code, schema).Errors.Select(d => d.Message));
			Diagnostic added = TinyCompiler.Compile(Renamed(code, index, v, name), schema).Errors
				.FirstOrDefault(d => !before.Contains(d.Message));
			return added?.Message;
		}

		void ApplyRename(SerializedProperty property, Model m, State state, SymbolState s, string name)
		{
			if (!(IndexOf(s, m)?.At(s.renameAt)?.Symbol is VariableSymbol v) || name == v.name) return;
			string code = Renamed(m.code, s.index, v, name);
			// The caret stays on the same character: each renamed name before it moves it by the change in length.
			int before = CodeIndex(m.display, state.cursor), caret = before;
			foreach (SymbolReference r in s.index.ReferencesTo(v))
				if (r.Span.End <= before) caret += name.Length - r.Span.Length;
				else if (r.Span.Start < before) caret += Mathf.Min(before - r.Span.Start, name.Length) - (before - r.Span.Start);
			SetCode(property, m, code, "Rename " + v.name, caret);
			ShowEdit(state, code, caret);
		}

		sealed class RenamePopup : PopupWindowContent
		{
			readonly string _old;
			readonly Func<string, string> _check;
			readonly Action<string> _done;
			string _name, _error;
			bool _focused;

			public RenamePopup(string old, Func<string, string> check, Action<string> done)
			{
				_old = _name = old;
				_check = check;
				_done = done;
			}

			public override Vector2 GetWindowSize() => new(280, _error == null ? 48 : 92);

			public override void OnGUI(Rect rect)
			{
				Event e = Event.current;
				if (e.type == EventType.KeyDown && e.keyCode is KeyCode.Return or KeyCode.KeypadEnter)
				{
					e.Use();
					_error = _check(_name);
					if (_error == null)
					{
						if (_name != _old) _done(_name);
						editorWindow.Close();
						return;
					}

					editorWindow.Repaint();
				}
				else if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
				{
					e.Use();
					editorWindow.Close();
					return;
				}

				GUILayout.Label($"Rename '{_old}' (Enter to rename, Esc to cancel)", EditorStyles.miniLabel);
				GUI.SetNextControlName("TinyRename");
				EditorGUI.BeginChangeCheck();
				_name = EditorGUILayout.TextField(_name);
				if (EditorGUI.EndChangeCheck()) _error = null;
				if (!_focused)
				{
					EditorGUI.FocusTextInControl("TinyRename");
					_focused = true;
				}

				if (_error != null) EditorGUILayout.HelpBox(_error, MessageType.Error);
			}
		}

		// ---- Info -------------------------------------------------------------------------------

		static IEnumerable<Diagnostic> DiagnosticsAt(Model m, int start, int end)
		{
			if (m.result == null) yield break;
			foreach (Diagnostic d in m.result.Diagnostics)
				if (d.Span.Start <= end && start <= d.Span.End)
					yield return d;
		}

		static void ShowInfo(Model m, SymbolState s, SymbolReference r, int at, bool byHover)
		{
			int start = r?.Span.Start ?? at, end = r?.Span.End ?? at;
			StringBuilder sb = new();
			if (r != null) sb.Append(Describe(r.Symbol));
			foreach (Diagnostic d in DiagnosticsAt(m, start, end))
			{
				if (sb.Length > 0) sb.Append('\n');
				string color = ColorUtility.ToHtmlStringRGB(d.IsError ? CodeStyles.ErrorColor : WarningColor);
				sb.Append("<color=#").Append(color).Append('>').Append(d.IsError ? "Error: " : "Warning: ")
					.Append(Escape(d.Message)).Append("</color>");
			}

			if (sb.Length == 0)
			{
				s.info = null;
				return;
			}

			Rect word = WordRect(s, m, start, end);
			s.info = sb.ToString();
			s.infoByHover = byHover;
			s.infoAnchor = new Rect(word.position + s.screenOffset, word.size);
			RepaintView();
		}

		static Color WarningColor => EditorGUIUtility.isProSkin ? new Color(1f, 0.8f, 0.3f) : new Color(0.6f, 0.45f, 0f);

		static string Escape(string text) => text.Replace("<", "<​");

		static string Describe(object symbol)
		{
			string Bold(string text) => "<b>" + Escape(text) + "</b>";
			switch (symbol)
			{
				case VariableSymbol v:
					string role = v.kind switch
					{
						VariableKind.Input => "in row",
						VariableKind.Output => "out row",
						VariableKind.Progress => "built-in progress (0..1)",
						_ => v.isRef ? "link row" : v.IsReadOnly ? "loop name (read-only)" : "variable",
					};
					if (v.isRef && v.kind == VariableKind.Local) role = "link row";
					return Bold(v.type.name + " " + v.name) + "   " + role;
				case GlobalSymbol g:
					return Bold(g.type.name + " " + g.name) + "   global (read-only)";
				case FunctionSymbol f:
					return Bold(Signature(f)) + "   " + FunctionRole(f);
				case IReadOnlyList<FunctionSymbol> list:
					return string.Join("\n", list.Select(f => Bold(Signature(f)) + "   " + FunctionRole(f)));
				case ConstructorSymbol c:
					return Bold(c.type.name + "(" + string.Join(", ", c.parameters.Select(p => p.name)) + ")") + "   constructor";
				case PropertySymbol p:
					string owner = p.getter.parameters.Length > 0 ? p.getter.parameters[0].name + "." : "";
					return Bold(p.type.name + " " + owner + p.name) + "   property" + (p.setter == null ? " (read-only)" : "");
				case TinyType t:
					string kind = t.kind switch
					{
						TypeKind.Value => "value type",
						TypeKind.Reference when t.IsState => "shared state",
						TypeKind.Reference => "reference type",
						TypeKind.Enum => "enum",
						_ => "built-in type",
					};
					return Bold(t.name) + "   " + kind + (t.hostType is Type host ? " (" + host.FullName + ")" : "");
				case string generic:
					return Bold(generic + (generic is "map" or "pair" ? "<K, V>" : "<T>")) + "   built-in " +
					       (generic switch { "pair" => "type", "state" => "shared state", _ => "collection" });
				default:
					return null;
			}
		}

		/// <summary>"Attack(IStats) → float", or "Transform.LookAt(Vector3)" for a method.</summary>
		static string Signature(FunctionSymbol f)
		{
			bool method = f.parameters.Length > 0 && f.parameters[0].FindMethods(f.name).Contains(f);
			string text = (method ? f.parameters[0].name + "." : "") + f.name + ParameterList(f, method ? 1 : 0);
			return f.returnType == TinyType.@void ? text : text + " → " + f.returnType.name;
		}

		/// <summary>"(any text, any value)": each parameter's type, and its name when the host gave one; from <paramref name="first"/> on.</summary>
		static string ParameterList(FunctionSymbol f, int first) =>
			"(" + string.Join(", ", Enumerable.Range(first, Mathf.Max(0, f.parameters.Length - first)).Select(i =>
				f.parameters[i].name + (f.parameterNames?[i] is string n && n.Length > 0 ? " " + n : ""))) +
			(f.isVariadic ? ", …" : "") + ")";

		static string FunctionRole(FunctionSymbol f) => f.kind switch
		{
			FunctionKind.Wait => "wait",
			FunctionKind.Coroutine => "coroutine",
			_ => f.parameters.Length > 0 && f.parameters[0].FindMethods(f.name).Contains(f) ? "method" : "function",
		};

		/// <summary>The mouse resting on a name or a squiggle for half a second shows its info, until it leaves.</summary>
		void TrackHover(Model m, SymbolState s)
		{
			Event e = Event.current;
			Vector2 mouse = e.mousePosition;
			if (e.type is not (EventType.Repaint or EventType.MouseMove or EventType.MouseLeaveWindow)) return;
			EditorWindow over = EditorWindow.mouseOverWindow;
			if (over != null && s.visible.Contains(mouse))
			{
				over.wantsMouseMove = true;
				over.wantsMouseEnterLeaveWindow = true;
			}

			int at = -1;
			if (e.type != EventType.MouseLeaveWindow && s.visible.Contains(mouse) && s.codeRect.Contains(mouse) &&
			    !string.IsNullOrEmpty(m.display))
			{
				GUIContent content = new(m.display);
				int index = s.style.GetCursorStringIndex(s.codeRect, content, mouse);
				Vector2 p = s.style.GetCursorPixelPosition(s.codeRect, content, index);
				float charWidth = s.style.CalcSize(new GUIContent("0")).x;
				if (Mathf.Abs(p.x - mouse.x) <= charWidth && mouse.y >= p.y - CodeLine && mouse.y <= p.y + CodeLine)
					at = CodeIndex(m.display, index);
			}

			SymbolReference r = at < 0 ? null : IndexOf(s, m)?.At(at);
			int start = r?.Span.Start ?? (at >= 0 && DiagnosticsAt(m, at, at).Any() ? at : -1);
			if (start != s.hoverStart)
			{
				s.hoverStart = start;
				s.hoverSince = EditorApplication.timeSinceStartup;
				if (s.infoByHover) s.info = null;
				RepaintView();
			}

			if (start < 0 || s.info != null || e.type != EventType.Repaint) return;
			if (EditorApplication.timeSinceStartup - s.hoverSince < 0.5) RepaintView();
			else ShowInfo(m, s, r, at, true);
		}

		/// <summary>The info box, over everything else of the field, under its word (or above it, near the field's bottom).</summary>
		static void DrawInfo(SerializedProperty property, Rect field)
		{
			SymbolState s = SymbolsOf(property);
			if (s.info == null || Event.current.type != EventType.Repaint) return;
			Rect word = new(GUIUtility.ScreenToGUIPoint(s.infoAnchor.position), s.infoAnchor.size);
			GUIStyle style = InfoStyle;
			GUIContent content = new(s.info);
			float width = Mathf.Min(style.CalcSize(content).x + 2, Mathf.Max(120, field.width - 8));
			float height = style.CalcHeight(content, width);
			float x = Mathf.Clamp(word.x, field.x, Mathf.Max(field.x, field.xMax - width));
			float y = word.yMax + 2 + height <= field.yMax ? word.yMax + 2 : word.y - height - 2;
			Rect box = new(x, y, width, height);
			EditorGUI.DrawRect(box, EditorGUIUtility.isProSkin ? new Color(0.17f, 0.17f, 0.17f) : new Color(0.93f, 0.93f, 0.93f));
			style.Draw(box, content, false, false, false, false);
		}

		static GUIStyle _infoStyle;

		static GUIStyle InfoStyle => _infoStyle ??= new GUIStyle(EditorStyles.helpBox)
		{
			richText = true, wordWrap = true, fontSize = 12, padding = new RectOffset(6, 6, 4, 4),
		};
	}
}
