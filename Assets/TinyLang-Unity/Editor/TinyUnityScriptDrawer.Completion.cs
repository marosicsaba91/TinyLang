using System.Collections.Generic;
using System.Linq;
using Tiny.Compiler;
using UnityEditor;
using UnityEngine;

namespace Tiny.Editor
{
	// Word completion in the code box: Ctrl+Space, the first letter of a name, or a '.' typed after a name opens a list of what fits there;
	// typing filters it (by prefix, or by capitals: MT finds MoveTowards), Up / Down pick, Tab or Enter puts it in, Esc closes.
	public sealed partial class TinyUnityScriptDrawer
	{
		sealed class CompletionItem
		{
			public string name, detail;

			/// <summary>A function's or method's overloads (their signatures), when it has more than one; else null.</summary>
			public string[] overloads;
		}

		/// <summary>At most this many names left in the list show every overload of theirs, a row each.</summary>
		const int _overloadsShownUpTo = 3;

		sealed class CompletionState
		{
			public bool open;

			// The code index the word being completed starts at; after a '.', the member's object type.
			public int start;
			public TinyType memberOf;
			public bool staticMembers;

			public List<CompletionItem> all, shown = new();
			public string filter;
			public int selected, scroll;
			public Rect anchor; // the word's start, on screen

			// The first letter of a name, or a '.' after a name, just typed (the code index after it), or the shortcut
			// (int.MaxValue: at the caret): the next pass opens the list.
			public int pendingOpen = -1;
		}

		static readonly Dictionary<string, CompletionState> _completions = new();

		static CompletionState CompletionOf(SerializedProperty p)
		{
			string key = FieldKey(p);
			if (!_completions.TryGetValue(key, out CompletionState c)) _completions[key] = c = new CompletionState();
			return c;
		}

		const int _completionRows = 8;

		static readonly string[] _keywords =
			{ "if", "else", "while", "loop", "for", "in", "out", "link", "fork", "stop", "break", "continue", "return", "invoke", "wait", "until", "all", "any", "change", "alloc", "reuse", "log", "true", "false" };

		static bool IdentChar(char c) => char.IsLetterOrDigit(c) || c == '_';

		/// <summary>Opens the list for the word at the caret (a code index), or for the members after a '.' there.</summary>
		static void OpenCompletion(SerializedProperty property, Model m, int caret)
		{
			CompletionState c = CompletionOf(property);
			int start = caret;
			while (start > 0 && IdentChar(m.code[start - 1])) start--;
			c.start = start;
			c.memberOf = null;
			c.staticMembers = false;
			if (start > 0 && m.code[start - 1] == '.')
			{
				if (MemberOwner(m, start - 1, out c.memberOf, out c.staticMembers)) c.all = MemberItems(c.memberOf, c.staticMembers);
				else if (IsShorthandDot(m.code, start - 1)) c.all = EnumValueItems(m, start - 1);
				else return;
			}
			else c.all = NameItems(m, start);

			c.open = true;
			c.filter = null;
			c.selected = c.scroll = 0;
			SymbolsOf(property).info = null;
			RepaintView();
		}

		/// <summary>The type of the name chain ending right before the '.' at <paramref name="dot"/>: a variable, a global, or a type (its static members).</summary>
		static bool MemberOwner(Model m, int dot, out TinyType type, out bool isStatic)
		{
			type = null;
			isStatic = false;
			int end = dot, start = dot;
			while (start > 0 && IdentChar(m.code[start - 1])) start--;
			if (start == end) return false;
			string name = m.code.Substring(start, end - start);
			if (start > 0 && m.code[start - 1] == '.')
			{
				if (!MemberOwner(m, start - 1, out TinyType owner, out bool ownerStatic)) return false;
				type = (ownerStatic ? owner.FindStaticProperty(name) : owner.FindProperty(name))?.type;
				return type != null;
			}

			VariableSymbol variable = m.result?.Variables.LastOrDefault(v => v.name == name && v.declarationSpan.Start < start);
			LanguageSchema schema = SchemaOf(m);
			type = variable?.type ?? schema?.FindGlobal(name)?.type;
			if (type == null && schema?.FindType(name) is TinyType t)
			{
				type = t;
				isStatic = true;
			}

			return type != null;
		}

		/// <summary>A '.' that starts an enum value written without its type (== .Fire), not one after a value.</summary>
		static bool IsShorthandDot(string code, int dot) =>
			dot == 0 || !IdentChar(code[dot - 1]) && code[dot - 1] is not (')' or ']' or '"' or '.');

		/// <summary>
		/// The values that fit an enum value written without its type: those of the enum on the other side of an
		/// '==', '!=' or '=' before the '.', or else the values of every enum of the language.
		/// </summary>
		static List<CompletionItem> EnumValueItems(Model m, int dot)
		{
			string code = m.code;
			int end = dot;
			while (end > 0 && code[end - 1] == ' ') end--;
			int operatorEnd = end;
			if (end >= 2 && code[end - 1] == '=' && code[end - 2] is '=' or '!') end -= 2;
			else if (end >= 1 && code[end - 1] == '=' && (end == 1 || code[end - 2] is not ('<' or '>' or '+' or '-' or '*' or '/' or '^'))) end--;
			while (end > 0 && end < operatorEnd && code[end - 1] == ' ') end--;
			IEnumerable<TinyType> enums = end < operatorEnd && MemberOwner(m, end, out TinyType target, out bool isStatic) && !isStatic && target.kind == TypeKind.Enum
				? new[] { target }
				: SchemaOf(m)?.Types.Where(t => t.kind == TypeKind.Enum) ?? Enumerable.Empty<TinyType>();
			return enums.SelectMany(t => t.StaticProperties.Select(p => new CompletionItem { name = p.name, detail = t.name })).ToList();
		}

		static List<CompletionItem> MemberItems(TinyType type, bool isStatic)
		{
			IEnumerable<PropertySymbol> properties = isStatic ? type.StaticProperties : type.Properties;
			IEnumerable<FunctionSymbol> methods = isStatic ? type.StaticMethods : type.Methods;
			string Detail(FunctionSymbol f) =>
				ParameterList(f, 1) +
				(f.returnType == TinyType.@void ? "" : " → " + f.returnType.name);
			return properties.Select(p => new CompletionItem { name = p.name, detail = p.type.name })
				.Concat(methods.GroupBy(f => f.name).Select(g => Item(g.Key, g.Select(Detail).ToArray())))
				.ToList();
		}

		static CompletionItem Item(string name, string[] signatures) => new()
		{
			name = name,
			detail = signatures[0] + (signatures.Length > 1 ? $"  (+{signatures.Length - 1})" : ""),
			overloads = signatures.Length > 1 ? signatures : null,
		};

		static List<CompletionItem> NameItems(Model m, int start)
		{
			List<CompletionItem> items = new();
			HashSet<string> names = new();

			void Add(string name, string detail, string[] overloads = null)
			{
				if (!names.Add(name)) return;
				items.Add(overloads != null ? Item(name, overloads) : new CompletionItem { name = name, detail = detail });
			}

			if (m.result != null)
				foreach (VariableSymbol v in m.result.Variables.Reverse())
					if (v.declarationSpan.Start < start && v.kind != VariableKind.Progress)
						Add(v.name, v.type.name);
			if (m.field.Script.Kind.RunsOverTime()) Add("prog", "float");

			LanguageSchema schema = SchemaOf(m);
			if (schema != null)
			{
				foreach (GlobalSymbol g in schema.Globals) Add(g.name, g.type.name);
				foreach (string f in schema.FunctionNames)
				{
					IReadOnlyList<FunctionSymbol> overloads = schema.FindFunctions(f);
					if (overloads.Count > 0) Add(f, null, overloads.Select(Signature).ToArray());
				}

				foreach (TinyType t in schema.Types) Add(t.name, "type");
			}

			foreach (string g in new[] { "list", "set", "map", "pair", "state" }) Add(g, "built-in type");
			foreach (string k in _keywords) Add(k, "keyword");
			return items;
		}

		/// <summary>The name matches the typed text: by prefix (any case), or by its capitals (MT: MoveTowards).</summary>
		static bool Fits(string name, string typed)
		{
			if (typed.Length == 0 || name.StartsWith(typed, System.StringComparison.OrdinalIgnoreCase)) return true;
			if (!typed.All(char.IsUpper)) return false;
			string capitals = new(name.Where(char.IsUpper).ToArray());
			return capitals.StartsWith(typed, System.StringComparison.Ordinal);
		}

		/// <summary>
		/// The open list, before the code box's TextArea: closes it when the caret leaves the word, refilters it,
		/// and takes Up, Down and Esc.
		/// </summary>
		static void CompletionBeforeText(SerializedProperty property, Model m, State state, bool focused)
		{
			// Unity also runs the drawer outside the view to look up tooltips, where nothing has the focus.
			if (!InEditorView) return;
			CompletionState c = CompletionOf(property);
			int caret = CodeIndex(m.display, focused && FocusedTextEditor() is TextEditor te ? te.cursorIndex : state.cursor);
			// The focused control's name is only sure in a repaint: in the layout pass after a used key it isn't found.
			Event e = Event.current;
			if (c.pendingOpen >= 0 && focused)
			{
				int at = c.pendingOpen == int.MaxValue ? caret : c.pendingOpen;
				c.pendingOpen = -1;
				if (at <= m.code.Length) OpenCompletion(property, m, at);
			}

			if (!c.open) return;
			if (!focused && e.type == EventType.Repaint || e.type == EventType.MouseDown || caret < c.start || caret > m.code.Length ||
			    m.code.Substring(c.start, caret - c.start).Any(ch => !IdentChar(ch)))
			{
				c.open = false;
				RepaintView();
				return;
			}

			string typed = m.code.Substring(c.start, caret - c.start);
			if (typed != c.filter)
			{
				c.filter = typed;
				c.shown = c.all.Where(i => Fits(i.name, typed))
					.OrderBy(i => i.name.StartsWith(typed, System.StringComparison.Ordinal) ? 0 : 1)
					.ThenBy(i => i.name, System.StringComparer.OrdinalIgnoreCase).ToList();
				c.selected = c.scroll = 0;
			}

			SymbolState s = SymbolsOf(property);
			Rect word = WordRect(s, m, c.start, c.start);
			c.anchor = new Rect(word.position + s.screenOffset, word.size);

			if (e.type != EventType.KeyDown) return;
			switch (e.keyCode)
			{
				case KeyCode.Escape:
					c.open = false;
					e.Use();
					break;
				case KeyCode.DownArrow or KeyCode.UpArrow or KeyCode.PageDown or KeyCode.PageUp when c.shown.Count > 0:
					int step = e.keyCode switch
					{
						KeyCode.DownArrow => 1, KeyCode.UpArrow => -1, KeyCode.PageDown => _completionRows, _ => -_completionRows,
					};
					c.selected = Mathf.Clamp(c.selected + step, 0, c.shown.Count - 1);
					c.scroll = Mathf.Clamp(c.scroll, c.selected - _completionRows + 1, c.selected);
					e.Use();
					break;
				default:
					return;
			}

			RepaintView();
		}

		/// <summary>Tab with the list open: the picked name replaces the word at the caret. False when the list is closed or empty.</summary>
		static bool AcceptCompletion(SerializedProperty property, Model m, TextEditor te)
		{
			CompletionState c = CompletionOf(property);
			if (!c.open) return false;
			c.open = false;
			if (c.shown.Count == 0) return false;
			te.selectIndex = ToDisplayIndex(m.code, c.start);
			te.ReplaceSelection(c.shown[c.selected].name);
			return true;
		}

		/// <summary>
		/// After an edit of the code box: the first letter of a name, or a '.' after a name or starting an enum value
		/// (== .Fire), opens the list (not in a string or a comment).
		/// </summary>
		static void CompletionAfterEdit(SerializedProperty property, string before, string after)
		{
			Diff(before, after, out int start, out int removed, out int inserted);
			if (removed != 0 || inserted != 1 || CompletionOf(property).open) return;
			char typed = after[start];
			bool dot = typed == '.' && (start > 0 && IdentChar(after[start - 1]) || IsShorthandDot(after, start));
			bool word = (char.IsLetter(typed) || typed == '_') && (start == 0 || !IdentChar(after[start - 1]) && after[start - 1] != '.');
			int at = FromDisplay(after.Substring(0, start)).Length;
			if (!dot && !word || InStringOrComment(FromDisplay(after), at)) return;
			CompletionOf(property).pendingOpen = at + 1;
		}

		/// <summary>The position is in a string or after a '//' on its line (a rough check: block comments aren't seen).</summary>
		static bool InStringOrComment(string text, int index)
		{
			int lineStart = text.LastIndexOf('\n', Mathf.Max(0, index - 1)) + 1;
			bool inString = false;
			for (int i = lineStart; i < index; i++)
			{
				if (text[i] == '"' && (i == 0 || text[i - 1] != '\\')) inString = !inString;
				else if (!inString && text[i] == '/' && i + 1 < index && text[i + 1] == '/') return true;
			}

			return inString;
		}

		/// <summary>The list, over everything else of the field, under the word (or above it, near the field's bottom).</summary>
		static void DrawCompletion(SerializedProperty property, Rect field)
		{
			CompletionState c = CompletionOf(property);
			if (!c.open || c.shown.Count == 0 || Event.current.type != EventType.Repaint) return;
			Rect word = new(GUIUtility.ScreenToGUIPoint(c.anchor.position), c.anchor.size);
			GUIStyle style = CompletionStyle;
			float rowH = Mathf.Ceil(style.lineHeight) + 2;
			string grey = EditorGUIUtility.isProSkin ? "#9A9A9A" : "#6A6A6A";
			// A row per name; with only a few names left, a row per overload (each row knows its name's index).
			bool expand = c.shown.Count <= _overloadsShownUpTo;
			List<GUIContent> texts = new();
			List<int> itemOf = new();
			float width = 120;
			for (int i = c.scroll; i < Mathf.Min(c.scroll + _completionRows, c.shown.Count); i++)
			{
				CompletionItem item = c.shown[i];
				foreach (string detail in expand && item.overloads != null ? item.overloads : new[] { item.detail })
				{
					GUIContent text = new(Escape(item.name) + "   <color=" + grey + ">" + Escape(detail) + "</color>");
					texts.Add(text);
					itemOf.Add(i);
					width = Mathf.Max(width, style.CalcSize(text).x + 8);
				}
			}

			int rows = texts.Count;

			width = Mathf.Min(width, Mathf.Max(120, field.width - 8));
			float height = rows * rowH + 2;
			float x = Mathf.Clamp(word.x, field.x, Mathf.Max(field.x, field.xMax - width));
			float y = word.yMax + 2 + height <= field.yMax ? word.yMax + 2 : word.y - height - 2;
			Rect box = new(x, y, width, height);
			Color border = EditorGUIUtility.isProSkin ? new Color(0.1f, 0.1f, 0.1f) : new Color(0.6f, 0.6f, 0.6f);
			EditorGUI.DrawRect(box, border);
			EditorGUI.DrawRect(new Rect(x + 1, y + 1, width - 2, height - 2),
				EditorGUIUtility.isProSkin ? new Color(0.17f, 0.17f, 0.17f) : new Color(0.95f, 0.95f, 0.95f));
			for (int i = 0; i < texts.Count; i++)
			{
				Rect row = new(x + 1, y + 1 + i * rowH, width - 2, rowH);
				if (itemOf[i] == c.selected)
					EditorGUI.DrawRect(row, EditorGUIUtility.isProSkin ? new Color(0.17f, 0.36f, 0.53f) : new Color(0.6f, 0.75f, 0.95f));
				style.Draw(row, texts[i], false, false, false, false);
			}
		}

		static GUIStyle _completionStyle;

		static GUIStyle CompletionStyle => _completionStyle ??= new GUIStyle(EditorStyles.label)
		{
			richText = true, padding = new RectOffset(4, 4, 1, 1), clipping = TextClipping.Clip,
		};
	}
}
