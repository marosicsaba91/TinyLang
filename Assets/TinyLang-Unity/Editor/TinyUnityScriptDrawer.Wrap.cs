using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Tiny.Editor
{
	// Word wrap: the code box wraps its lines itself, so a wrapped row can go on one tab deeper than its line, the way
	// code broken over lines is written. Where a row wraps, the display text has a soft break: a zero-width U+FEFF, a
	// line break, and no-break spaces for the indent. FromDisplay drops it, so the code never sees it.
	public sealed partial class TinyUnityScriptDrawer
	{
		const char _softMark = '﻿';

		/// <summary>Characters a row holds in the field being drawn; 0: no word wrap.</summary>
		static int _wrapColumns;

		/// <summary>A soft break: before the code index <see cref="at"/>, the next row starts <see cref="indent"/> characters in.</summary>
		struct SoftBreak
		{
			public int at, indent;
		}

		static readonly List<SoftBreak> _noBreaks = new();
		static List<SoftBreak> _breaks = new();
		static string _breaksCode;
		static int _breaksColumns;

		/// <summary>Where the code's lines wrap at <see cref="_wrapColumns"/>: after a space when a row has one, else where it is full.</summary>
		static List<SoftBreak> BreaksOf(string code)
		{
			if (_wrapColumns <= 0) return _noBreaks;
			if (code == _breaksCode && _wrapColumns == _breaksColumns) return _breaks;

			List<SoftBreak> breaks = new();
			int tab = CodeStyles.TabWidth, lineStart = 0;
			while (lineStart <= code.Length)
			{
				int lineEnd = code.IndexOf('\n', lineStart);
				if (lineEnd < 0) lineEnd = code.Length;
				int tabs = 0;
				while (lineStart + tabs < lineEnd && code[lineStart + tabs] == '\t') tabs++;
				int indent = Mathf.Min((tabs + 1) * tab, _wrapColumns / 2);

				int rowStart = lineStart, col = 0, spaceBreak = -1;
				for (int i = lineStart; i < lineEnd;)
				{
					if (i > rowStart && code[i - 1] == ' ' && code[i] != ' ') spaceBreak = i;
					int width = code[i] == '\t' ? tab : 1;
					if (col + width > _wrapColumns && i > rowStart)
					{
						int at = spaceBreak > rowStart ? spaceBreak : i;
						while (at < lineEnd && (code[at] == ' ' || code[at] == '\t')) at++;
						if (at >= lineEnd) break;
						breaks.Add(new SoftBreak { at = at, indent = indent });
						rowStart = i = at;
						col = indent;
						spaceBreak = -1;
						continue;
					}

					col += width;
					i++;
				}

				lineStart = lineEnd + 1;
			}

			_breaksCode = code;
			_breaksColumns = _wrapColumns;
			return _breaks = breaks;
		}

		/// <summary>The code as the code box shows it: tabs as no-break spaces, and the soft breaks of word wrap.</summary>
		static string ToDisplay(string code)
		{
			List<SoftBreak> breaks = BreaksOf(code);
			if (breaks.Count == 0) return code.IndexOf('\t') < 0 ? code : code.Replace("\t", _displayTab);
			StringBuilder sb = new(code.Length + breaks.Count * 8);
			int next = 0;
			for (int i = 0; i < code.Length; i++)
			{
				if (next < breaks.Count && breaks[next].at == i) AppendSoftBreak(sb, breaks[next++].indent);
				if (code[i] == '\t') sb.Append(_displayTab);
				else sb.Append(code[i]);
			}

			return sb.ToString();
		}

		/// <summary>
		/// <see cref="ToDisplay"/> for the highlighted code (rich text of the same code): its tags and the characters
		/// that escape them are passed over, the code's own characters get the tabs and soft breaks.
		/// </summary>
		static string ToDisplayRich(string rich, string code)
		{
			List<SoftBreak> breaks = BreaksOf(code);
			StringBuilder sb = new(rich.Length + breaks.Count * 8);
			int p = 0, next = 0;
			for (int i = 0; i < rich.Length; i++)
			{
				char c = rich[i];
				if (c == '<' && i + 1 < rich.Length && "bisc/mqBISCMQ".IndexOf(rich[i + 1]) >= 0)
				{
					int close = rich.IndexOf('>', i);
					if (close < 0) close = rich.Length - 1;
					sb.Append(rich, i, close - i + 1);
					i = close;
					continue;
				}

				if (p >= code.Length || c != code[p])
				{
					sb.Append(c);
					continue;
				}

				if (next < breaks.Count && breaks[next].at == p) AppendSoftBreak(sb, breaks[next++].indent);
				if (c == '\t') sb.Append(_displayTab);
				else sb.Append(c);
				p++;
			}

			return sb.ToString();
		}

		static void AppendSoftBreak(StringBuilder sb, int indent) => sb.Append(_softMark).Append('\n').Append(_nbsp, indent);

		/// <summary>Maps an index in the code to the same place in <see cref="ToDisplay"/>'s text (after a soft break there).</summary>
		static int ToDisplayIndex(string code, int index) => new DisplayMap(code).Start(index);

		/// <summary>
		/// Maps code indices, given in rising order, to the display text in one pass. A span's start goes after a soft
		/// break there (where its row shows it); its end before one (at the end of the row it ends on).
		/// </summary>
		sealed class DisplayMap
		{
			readonly string _code;
			readonly List<SoftBreak> _breaks;
			int _index, _display, _next;

			public DisplayMap(string code)
			{
				_code = code;
				_breaks = BreaksOf(code);
			}

			public int Start(int index)
			{
				Advance(index);
				while (_next < _breaks.Count && _breaks[_next].at <= index) _display += 2 + _breaks[_next++].indent;
				return _display + index - _index;
			}

			public int End(int index)
			{
				if (index <= 0) return Start(index);
				int last = Start(index - 1);
				return last + (index - 1 < _code.Length && _code[index - 1] == '\t' ? CodeStyles.TabWidth : 1);
			}

			void Advance(int index)
			{
				for (; _index < index && _index < _code.Length; _index++)
					_display += _code[_index] == '\t' ? CodeStyles.TabWidth : 1;
			}
		}

		/// <summary>
		/// The soft break at or around a display index: from its mark (<paramref name="start"/>) to the end of its
		/// indent (<paramref name="end"/>), both ends included. False when the index isn't at one.
		/// </summary>
		static bool SoftBreakAt(string text, int index, out int start, out int end)
		{
			start = end = -1;
			if (index < 0 || index > text.Length) return false;
			if (index + 1 < text.Length && text[index] == _softMark && text[index + 1] == '\n') start = index;
			else
			{
				int k = index;
				while (k > 0 && text[k - 1] == _nbsp) k--;
				if (k >= 2 && text[k - 1] == '\n' && text[k - 2] == _softMark) start = k - 2;
				else if (k == index && k >= 1 && k < text.Length && text[k - 1] == _softMark && text[k] == '\n') start = k - 1;
				else return false;
			}

			end = start + 2;
			while (end < text.Length && text[end] == _nbsp) end++;
			return index <= end;
		}

		/// <summary>Characters of the code font that fit in a row of the code column.</summary>
		static int WrapColumns(float width, GUIStyle style)
		{
			GUIContent ten = new("0000000000");
			Rect rect = new(0, 0, 10000, 100);
			float charWidth = (style.GetCursorPixelPosition(rect, ten, 10).x - style.GetCursorPixelPosition(rect, ten, 0).x) / 10;
			return Mathf.Max(12, Mathf.FloorToInt((width - style.padding.horizontal - 2) / Mathf.Max(1, charWidth)));
		}

		/// <summary>
		/// The focused code box still shows the text of before a new wrap (after an edit, or a new width): it gets the
		/// new display text, its caret on the same code characters.
		/// </summary>
		static void FollowWrap(Model m, bool focused)
		{
			if (!focused || !(FocusedTextEditor() is TextEditor te) || te.text == m.display || FromDisplay(te.text) != m.code) return;
			string old = te.text;
			int cursor = ToDisplayIndex(m.code, CodeIndex(old, te.cursorIndex));
			int select = ToDisplayIndex(m.code, CodeIndex(old, te.selectIndex));
			te.text = m.display;
			te.cursorIndex = cursor;
			te.selectIndex = select;
		}
	}
}
