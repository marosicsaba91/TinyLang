using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;

namespace Tiny.Editor
{
	enum TinyCommand { Find, Replace, Save, Format, Rename, GoToDeclaration, Info, Complete, MoveLinesUp, MoveLinesDown }

	/// <summary>One key press: a key and its modifiers. Ctrl is the action key (Cmd on macOS).</summary>
	readonly struct KeyStroke : IEquatable<KeyStroke>
	{
		public readonly KeyCode key;
		public readonly bool ctrl, shift, alt;

		public KeyStroke(KeyCode key, bool ctrl = false, bool shift = false, bool alt = false)
		{
			this.key = key;
			this.ctrl = ctrl;
			this.shift = shift;
			this.alt = alt;
		}

		public static KeyStroke Of(Event e) => new(e.keyCode, TinyShortcuts.ActionKey(e), e.shift, e.alt);

		public bool Equals(KeyStroke o) => key == o.key && ctrl == o.ctrl && shift == o.shift && alt == o.alt;
		public override bool Equals(object o) => o is KeyStroke k && Equals(k);
		public override int GetHashCode() => ((int)key << 3) | (ctrl ? 1 : 0) | (shift ? 2 : 0) | (alt ? 4 : 0);

		public override string ToString() =>
			(ctrl ? TinyShortcuts.CtrlName + "+" : "") + (shift ? "Shift+" : "") + (alt ? "Alt+" : "") + KeyName(key);

		static string KeyName(KeyCode k) => k switch
		{
			>= KeyCode.Alpha0 and <= KeyCode.Alpha9 => ((char)('0' + (k - KeyCode.Alpha0))).ToString(),
			_ => k.ToString(),
		};

		public static bool TryParse(string text, out KeyStroke stroke)
		{
			stroke = default;
			bool ctrl = false, shift = false, alt = false;
			string[] parts = text.Split('+');
			for (int i = 0; i < parts.Length - 1; i++)
				switch (parts[i].Trim())
				{
					case "Ctrl" or "Cmd": ctrl = true; break;
					case "Shift": shift = true; break;
					case "Alt": alt = true; break;
					default: return false;
				}

			string name = parts[^1].Trim();
			if (name.Length == 1 && char.IsDigit(name[0])) name = "Alpha" + name;
			if (!Enum.TryParse(name, out KeyCode key) || key == KeyCode.None) return false;
			stroke = new KeyStroke(key, ctrl, shift, alt);
			return true;
		}
	}

	/// <summary>
	/// The code box's shortcuts: one key press or a chord of two (Ctrl+K, Ctrl+D), set in Preferences > TinyLang
	/// and kept in EditorPrefs.
	/// </summary>
	[NoAutoStaticsCleanup]
	static class TinyShortcuts
	{
		public static readonly TinyCommand[] All = (TinyCommand[])Enum.GetValues(typeof(TinyCommand));

		static readonly Dictionary<TinyCommand, KeyStroke[]> _defaults = new()
		{
			[TinyCommand.Find] = new[] { new KeyStroke(KeyCode.F, true) },
			[TinyCommand.Replace] = new[] { new KeyStroke(KeyCode.H, true) },
			[TinyCommand.Save] = new[] { new KeyStroke(KeyCode.S, true) },
			[TinyCommand.Format] = new[] { new KeyStroke(KeyCode.K, true), new KeyStroke(KeyCode.D, true) },
			[TinyCommand.Rename] = new[] { new KeyStroke(KeyCode.F2) },
			[TinyCommand.GoToDeclaration] = new[] { new KeyStroke(KeyCode.F12) },
			[TinyCommand.Info] = new[] { new KeyStroke(KeyCode.K, true), new KeyStroke(KeyCode.I, true) },
			[TinyCommand.Complete] = new[] { new KeyStroke(KeyCode.Space, true) },
			[TinyCommand.MoveLinesUp] = new[] { new KeyStroke(KeyCode.UpArrow, alt: true) },
			[TinyCommand.MoveLinesDown] = new[] { new KeyStroke(KeyCode.DownArrow, alt: true) },
		};

		static readonly Dictionary<TinyCommand, KeyStroke[]> _bindings = new();

		public static string CtrlName => Application.platform == RuntimePlatform.OSXEditor ? "Cmd" : "Ctrl";

		public static bool ActionKey(Event e) => Application.platform == RuntimePlatform.OSXEditor ? e.command : e.control;

		public static string Label(TinyCommand c) => c switch
		{
			TinyCommand.Find => "Find",
			TinyCommand.Replace => "Replace",
			TinyCommand.Save => "Save",
			TinyCommand.Format => "Format code",
			TinyCommand.Rename => "Rename",
			TinyCommand.GoToDeclaration => "Go to declaration",
			TinyCommand.Info => "Info",
			TinyCommand.Complete => "Complete word",
			TinyCommand.MoveLinesUp => "Move lines up",
			TinyCommand.MoveLinesDown => "Move lines down",
			_ => c.ToString(),
		};

		static string PrefKey(TinyCommand c) => "TinyLang.Shortcut." + c;

		public static KeyStroke[] Get(TinyCommand c)
		{
			if (_bindings.TryGetValue(c, out KeyStroke[] b)) return b;
			b = Parse(EditorPrefs.GetString(PrefKey(c), "")) ?? _defaults[c];
			_bindings[c] = b;
			return b;
		}

		public static void Set(TinyCommand c, KeyStroke[] strokes)
		{
			_bindings[c] = strokes;
			EditorPrefs.SetString(PrefKey(c), Format(strokes));
		}

		public static void Reset(TinyCommand c)
		{
			_bindings.Remove(c);
			EditorPrefs.DeleteKey(PrefKey(c));
		}

		public static bool IsDefault(TinyCommand c) => Get(c).SequenceEqual(_defaults[c]);

		public static string Format(KeyStroke[] strokes) => string.Join(", ", strokes);

		/// <summary>The binding of a command as text, for menus and tooltips.</summary>
		public static string Text(TinyCommand c) => Format(Get(c));

		static KeyStroke[] Parse(string text)
		{
			if (string.IsNullOrEmpty(text)) return null;
			string[] parts = text.Split(',');
			KeyStroke[] strokes = new KeyStroke[parts.Length];
			for (int i = 0; i < parts.Length; i++)
				if (!KeyStroke.TryParse(parts[i], out strokes[i]))
					return null;
			return strokes.Length is 1 or 2 ? strokes : null;
		}

		/// <summary>The commands bound to the same keys, or whose binding starts another's (that one could never run).</summary>
		public static TinyCommand? ConflictOf(TinyCommand c)
		{
			KeyStroke[] mine = Get(c);
			foreach (TinyCommand other in All)
			{
				if (other == c) continue;
				KeyStroke[] theirs = Get(other);
				int n = Mathf.Min(mine.Length, theirs.Length);
				if (mine.Take(n).SequenceEqual(theirs.Take(n))) return other;
			}

			return null;
		}

		static KeyStroke? _pending;
		static bool _swallowCharacter;

		/// <summary>
		/// Feeds a KeyDown to the shortcuts. True when the event is part of a shortcut (use it): the first key of a
		/// chord (then <paramref name="command"/> is null), a whole shortcut, or the character half of a key press
		/// that was one.
		/// </summary>
		public static bool Match(Event e, out TinyCommand? command)
		{
			command = null;
			if (e.type != EventType.KeyDown) return false;
			// Ctrl+Space can come as its character half only (no key code).
			KeyCode key = e.keyCode == KeyCode.None && e.character == ' ' && ActionKey(e) && !_swallowCharacter
				? KeyCode.Space
				: e.keyCode;
			if (key == KeyCode.None) return e.character != 0 && _swallowCharacter;
			if (key is KeyCode.LeftControl or KeyCode.RightControl or KeyCode.LeftShift or KeyCode.RightShift
			    or KeyCode.LeftAlt or KeyCode.RightAlt or KeyCode.LeftCommand or KeyCode.RightCommand)
				return false;

			KeyStroke stroke = new(key, ActionKey(e), e.shift, e.alt);
			KeyStroke? first = _pending;
			_pending = null;
			_swallowCharacter = false;
			foreach (TinyCommand c in All)
			{
				KeyStroke[] b = Get(c);
				if (first is KeyStroke f)
				{
					if (b.Length == 2 && b[0].Equals(f) && b[1].Equals(stroke)) command = c;
				}
				else if (b.Length == 1 && b[0].Equals(stroke)) command = c;
				else if (b.Length == 2 && b[0].Equals(stroke)) _pending = stroke;

				if (command != null) break;
			}

			if (command != null) _pending = null;
			_swallowCharacter = command != null || _pending != null;
			return _swallowCharacter;
		}
	}
}
