using System.Collections.Generic;
using Tiny.Compiler;

namespace Tiny
{
	/// <summary>A row of the variables table: a declaration, or an in / out row.</summary>
	public sealed class VariableRow
	{
		public int line;

		/// <summary>in, out, link, loop, or empty for a plain local.</summary>
		public string role;

		public VariableSymbol symbol;
		public VariableDeclaration declaration;
		public HeaderRow header;

		/// <summary>"[role] type name".</summary>
		public string Text => (role.Length > 0 ? role + " " : "") + symbol.type.name + " " + symbol.name;
	}

	/// <summary>The lines of a compiled code that show a value: its declarations and its in / out rows, and the variables table made of them.</summary>
	public sealed class ScriptLines
	{
		/// <summary>The first declaration of each line (1-based).</summary>
		public readonly Dictionary<int, VariableDeclaration> declarations = new();

		/// <summary>The in / out rows by line.</summary>
		public readonly Dictionary<int, HeaderRow> headers = new();

		/// <summary>The declarations a for loop makes (its counter, or its item, key and value).</summary>
		public readonly HashSet<VariableDeclaration> loops = new();

		/// <summary>The variables table's rows, in code order.</summary>
		public readonly List<VariableRow> rows = new();

		public ScriptLines(CompileResult result)
		{
			if (result == null) return;
			Collect(result.Script.Statements);
			foreach (HeaderRow row in result.Script.Header)
				if (row.Symbol != null && !headers.ContainsKey(row.Span.Line))
					headers[row.Span.Line] = row;

			foreach (KeyValuePair<int, VariableDeclaration> kv in declarations)
			{
				VariableDeclaration d = kv.Value;
				if (d.Symbol == null) continue;
				string role = d.IsRef ? "link" : loops.Contains(d) ? "loop" : "";
				rows.Add(new VariableRow { line = kv.Key, role = role, symbol = d.Symbol, declaration = d });
			}

			foreach (KeyValuePair<int, HeaderRow> kv in headers)
				if (!declarations.ContainsKey(kv.Key))
					rows.Add(new VariableRow { line = kv.Key, role = kv.Value.IsOutput ? "out" : "in", symbol = kv.Value.Symbol, header = kv.Value });
			rows.Sort((a, b) => a.line.CompareTo(b.line));
		}

		void Collect(List<Statement> statements)
		{
			foreach (Statement s in statements) Collect(s);
		}

		void Collect(Statement s)
		{
			switch (s)
			{
				case VariableDeclaration d:
					declarations.TryAdd(d.Span.Line, d);
					if (d.Initializer is ForkExpression f && f.Body != null) Collect(f.Body.Statements);
					break;
				case IfStatement i:
					foreach (IfBranch b in i.Branches) Collect(b.Body.Statements);
					if (i.Else != null) Collect(i.Else.Statements);
					break;
				case WhileStatement w:
					Collect(w.Body.Statements);
					break;
				case ForStatement fo:
					if (fo.Initializer is VariableDeclaration counter) loops.Add(counter);
					if (fo.Initializer != null) Collect(fo.Initializer);
					if (fo.Body != null) Collect(fo.Body.Statements);
					break;
				case ExpressionStatement e when e.Expression is ForkExpression fe && fe.Body != null:
					Collect(fe.Body.Statements);
					break;
				case Assignment a when a.Value is ForkExpression fa && fa.Body != null:
					Collect(fa.Body.Statements);
					break;
			}
		}
	}
}
