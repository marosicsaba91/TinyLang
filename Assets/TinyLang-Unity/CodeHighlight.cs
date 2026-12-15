using System.Collections.Generic;
using System.Text;
using Tiny.Compiler;
using Unity.Scripting.LifecycleManagement;

namespace Tiny
{
	/// <summary>The code's colors as rich-text hex, for a dark or a light background.</summary>
	public sealed class CodePalette
	{
		public string keyword, function, variable, number, @string, comment, link, side, plain;

		/// <summary>Reference types: objects, list / set / map, task.</summary>
		public string type;

		/// <summary>Value (data) types: bool, int, float, string, registered values (Vector2...), enums, pair.</summary>
		public string valueType;

		[NoAutoStaticsCleanup] public static readonly CodePalette Dark = new()
		{
			keyword = "#C586C0", type = "#4EC9B0", valueType = "#86C691", function = "#DCDCAA", variable = "#9CDCFE",
			number = "#B5CEA8", @string = "#CE9178", comment = "#6A9955", link = "#C586C0", side = "#569CD6", plain = "#D4D4D4",
		};

		[NoAutoStaticsCleanup] public static readonly CodePalette Light = new()
		{
			keyword = "#AF00DB", type = "#267F99", valueType = "#2E7D32", function = "#795E26", variable = "#001080",
			number = "#098658", @string = "#A31515", comment = "#008000", link = "#AF00DB", side = "#0000FF", plain = "#1E1E1E",
		};

		public string TypeOf(TinyType t) =>
			t.kind is TypeKind.Reference or TypeKind.List or TypeKind.Set or TypeKind.Map or TypeKind.Task ? type : valueType;

		/// <summary>The color of a variables table role: in, out, link, loop, or none.</summary>
		public string Role(string role) => role switch
		{
			"in" => number,
			"out" => @string,
			"link" => link,
			"loop" => keyword,
			_ => plain,
		};
	}

	/// <summary>Syntax highlighting of TinyLang code as rich text, shared by the Inspector and the in-game editor.</summary>
	public static class CodeHighlight
	{
		public static string Colored(string text, string hex) => "<color=" + hex + ">" + Escape(text) + "</color>";

		/// <summary>Keeps code text from being read as a rich-text tag.</summary>
		public static string Escape(string text)
		{
			if (text.IndexOf('<') < 0) return text;
			StringBuilder sb = new(text.Length + 8);
			for (int i = 0; i < text.Length; i++)
			{
				sb.Append(text[i]);
				if (text[i] == '<' && i + 1 < text.Length && "bisc/mqBISCMQ".IndexOf(text[i + 1]) >= 0) sb.Append('​');
			}
			return sb.ToString();
		}

		/// <summary>Rich text for the code, colored by token. The characters are exactly the code's, so it lines up with an editable text.</summary>
		public static string Highlight(string code, LanguageSchema schema, CodePalette p)
		{
			if (string.IsNullOrEmpty(code)) return "";
			List<Token> tokens = Lexer.Tokenize(code, new());
			StringBuilder sb = new(code.Length * 2);
			int pos = 0;
			for (int t = 0; t < tokens.Count; t++)
			{
				Token tok = tokens[t];
				if (tok.kind == TokenKind.EndOfFile || tok.kind == TokenKind.NewLine ||
				    tok.kind == TokenKind.Indent || tok.kind == TokenKind.Dedent) continue;
				if (tok.span.Start > pos) AppendGap(sb, code, pos, tok.span.Start, p);
				string text = code.Substring(tok.span.Start, tok.span.Length);
				sb.Append(Colored(text, ColorOf(tok, t > 0 ? tokens[t - 1] : null, t + 1 < tokens.Count ? tokens[t + 1] : null, schema, p)));
				pos = tok.span.End;
			}
			if (pos < code.Length) AppendGap(sb, code, pos, code.Length, p);
			return sb.ToString();
		}

		/// <summary>A type's name in the code's colors: map&lt;string, list&lt;int&gt;&gt; colors each part.</summary>
		public static string ColoredType(TinyType t, CodePalette p)
		{
			if (!t.IsCollection && t.kind != TypeKind.Pair) return Colored(t.name, p.TypeOf(t));
			StringBuilder sb = new StringBuilder(Colored(t.name.Substring(0, t.name.IndexOf('<')), p.TypeOf(t))).Append(Colored("<", p.plain));
			if (t.KeyType != null) sb.Append(ColoredType(t.KeyType, p)).Append(Colored(", ", p.plain));
			return sb.Append(ColoredType(t.ElementType, p)).Append(Colored(">", p.plain)).ToString();
		}

		/// <summary>A variables table row's "[role] type name" in the code's colors.</summary>
		public static string ColoredRow(VariableRow row, CodePalette p)
		{
			StringBuilder sb = new();
			if (row.role.Length > 0) sb.Append(Colored(row.role + " ", p.Role(row.role)));
			return sb.Append(ColoredType(row.symbol.type, p)).Append(' ').Append(Colored(row.symbol.name, p.variable)).ToString();
		}

		/// <summary>Whitespace, comments and characters the lexer skipped.</summary>
		static void AppendGap(StringBuilder sb, string code, int from, int to, CodePalette p)
		{
			int i = from;
			while (i < to)
			{
				int comment = i;
				while (comment + 1 < to && !(code[comment] == '/' && (code[comment + 1] == '/' || code[comment + 1] == '*'))) comment++;
				if (comment + 1 >= to)
				{
					sb.Append(Colored(code.Substring(i, to - i), p.plain));
					return;
				}
				if (comment > i) sb.Append(Colored(code.Substring(i, comment - i), p.plain));
				int end = code[comment + 1] == '/' ? code.IndexOf('\n', comment) : Lexer.BlockCommentEnd(code, comment);
				if (end < 0 || end > to) end = to;
				sb.Append(Colored(code.Substring(comment, end - comment), p.comment));
				i = end;
			}
		}

		static string ColorOf(Token tok, Token previous, Token next, LanguageSchema schema, CodePalette p)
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
				case TokenKind.Alloc:
				case TokenKind.Reuse:
				case TokenKind.Log:
					return p.keyword;
				case TokenKind.True:
				case TokenKind.False:
					return p.side;
				case TokenKind.IntLiteral:
				case TokenKind.FloatLiteral:
					return p.number;
				case TokenKind.StringLiteral:
					return p.@string;
				case TokenKind.Identifier:
					if ((previous == null || tok.PrecededByNewLine) && next != null && next.kind == TokenKind.Identifier && !next.PrecededByNewLine)
					{
						// The in / out / link row keywords, in the State view's role colors.
						if (tok.text == "link") return p.link;
						if (tok.text == "in") return p.number;
						if (tok.text == "out") return p.@string;
					}
					if (tok.text == TypeChecker.ProgressName || tok.text == "in") return p.keyword; // the built-in 'prog', for (x in list)
					if (previous != null && (previous.kind == TokenKind.Wait || previous.text is "until" or "change") && Parser.IsWaitForm(tok.text) &&
						(tok.text == "until" || (next != null && !next.PrecededByNewLine))) return p.keyword; // wait until / all / any, until change all …
					if (LanguageSchema.IsGenericName(tok.text)) return tok.text == "pair" ? p.valueType : p.type;
					if (schema != null && schema.FindType(tok.text) is TinyType type) return p.TypeOf(type);
					if (next != null && next.kind == TokenKind.OpenParen) return p.function;
					return p.variable;
				default:
					return p.plain;
			}
		}
	}
}
