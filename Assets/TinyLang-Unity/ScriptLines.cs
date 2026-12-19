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

		/// <summary>The 'return value' lines: they show the output's value.</summary>
		public readonly Dictionary<int, ReturnStatement> returns = new();

		/// <summary>The variables table's rows, in code order.</summary>
		public readonly List<VariableRow> rows = new();

		public ScriptLines(CompileResult result)
		{
			if (result == null) return;
			Collect(result.Script.statements);
			foreach (HeaderRow row in result.Script.header)
				if (row.symbol != null && !headers.ContainsKey(row.span.Line))
					headers[row.span.Line] = row;

			foreach (KeyValuePair<int, VariableDeclaration> kv in declarations)
			{
				VariableDeclaration d = kv.Value;
				if (d.symbol == null) continue;
				string role = d.isRef ? "link" : loops.Contains(d) ? "loop" : "";
				rows.Add(new VariableRow { line = kv.Key, role = role, symbol = d.symbol, declaration = d });
			}

			foreach (KeyValuePair<int, HeaderRow> kv in headers)
				if (!declarations.ContainsKey(kv.Key))
					rows.Add(new VariableRow { line = kv.Key, role = kv.Value.isOutput ? "out" : "in", symbol = kv.Value.symbol, header = kv.Value });

			// An output with no out row ('return value' only) is listed at its first return.
			HeaderRow output = result.Script.result;
			if (output?.symbol != null)
				rows.Add(new VariableRow { line = output.span.Line, role = "out", symbol = output.symbol, header = output });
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
					declarations.TryAdd(d.span.Line, d);
					if (d.initializer is ForkExpression f && f.body != null) Collect(f.body.statements);
					break;
				case IfStatement i:
					foreach (IfBranch b in i.branches) Collect(b.body.statements);
					if (i.@else != null) Collect(i.@else.statements);
					break;
				case WhileStatement w:
					Collect(w.body.statements);
					break;
				case ForStatement fo:
					if (fo.initializer is VariableDeclaration counter) loops.Add(counter);
					if (fo.initializer != null) Collect(fo.initializer);
					if (fo.body != null) Collect(fo.body.statements);
					break;
				case ExpressionStatement e when e.expression is ForkExpression fe && fe.body != null:
					Collect(fe.body.statements);
					break;
				case Assignment a when a.value is ForkExpression fa && fa.body != null:
					Collect(fa.body.statements);
					break;
				case ReturnStatement { value: not null } r:
					returns.TryAdd(r.span.Line, r);
					break;
			}
		}
	}
}
