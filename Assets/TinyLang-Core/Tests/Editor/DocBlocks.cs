using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Tiny.Compiler;
using Tiny.Runtime;

namespace Tiny.Docs
{
	/// <summary>A fenced code block of the docs/ pages, with the check comment above it.</summary>
	public sealed class DocBlock
	{
		public string file;
		public int line;
		public string fence;
		public string code;
		/// <summary>The words of the &lt;!-- check: ... --&gt; comment on the line before the fence; empty without one.</summary>
		public string[] check = Array.Empty<string>();
		/// <summary>The file name a TinyLang block is shown as, such as xpForLevel.tiny (a word of the check comment); null without one.</summary>
		public string name;

		public override string ToString() => $"docs/{file}:{line}";
	}

	/// <summary>
	/// Reads the code blocks of the GitHub Pages docs (docs/**/*.md) and checks them.
	/// A TinyLang block is fenced ```tiny and has a comment on the line above it:
	/// <c>&lt;!-- check: coroutine --&gt;</c> (compiled and run with the docs' GameLang), <c>&lt;!-- check: method shop --&gt;</c>
	/// (with ShopLang), <c>&lt;!-- check: event unity --&gt;</c> (by the Unity tests), or <c>&lt;!-- check: none --&gt;</c>
	/// for a fragment. A C# block (```csharp) with <c>&lt;!-- check: csharp path --&gt;</c> must appear in that file
	/// of the repository, line by line (indentation ignored), so it is compiled and tested there. A word ending in .tiny
	/// names the block as a file (<c>&lt;!-- check: method xpForLevel.tiny --&gt;</c>) that the C# examples read (DocsFile.cs).
	/// System.IO.File is written out here: in this namespace File is the docs' one.
	/// </summary>
	public static class DocBlocks
	{
		static readonly Regex CheckComment = new(@"^<!--\s*check:\s*(.*?)\s*-->$");

		/// <summary>The repository root: the first folder up from here that holds docs/index.md.</summary>
		public static string Root()
		{
			foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
				for (DirectoryInfo d = new(start); d != null; d = d.Parent)
					if (System.IO.File.Exists(Path.Combine(d.FullName, "docs", "index.md")))
						return d.FullName;
			throw new InvalidOperationException("docs/index.md not found above " + Directory.GetCurrentDirectory());
		}

		public static List<DocBlock> All()
		{
			string docs = Path.Combine(Root(), "docs");
			List<DocBlock> blocks = new();
			foreach (string path in Directory.GetFiles(docs, "*.md", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
			{
				string file = Path.GetRelativePath(docs, path).Replace('\\', '/');
				string[] lines = System.IO.File.ReadAllText(path).Replace("\r\n", "\n").Split('\n');
				string before = "";
				for (int i = 0; i < lines.Length; i++)
				{
					string trimmed = lines[i].Trim();
					if (!trimmed.StartsWith("```"))
					{
						if (trimmed.Length > 0) before = trimmed;
						continue;
					}
					string indent = lines[i].Substring(0, lines[i].IndexOf('`'));
					DocBlock block = new() { file = file, line = i + 1, fence = trimmed.Substring(3).Trim() };
					Match m = CheckComment.Match(before);
					if (m.Success)
					{
						string[] words = m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
						block.name = words.FirstOrDefault(w => w.EndsWith(".tiny"));
						block.check = words.Where(w => w != block.name).ToArray();
					}
					List<string> code = new();
					for (i++; i < lines.Length && lines[i].Trim() != "```"; i++)
						code.Add(lines[i].StartsWith(indent) ? lines[i].Substring(indent.Length) : lines[i]);
					block.code = string.Join("\n", code);
					blocks.Add(block);
					before = "";
				}
			}
			return blocks;
		}

		/// <summary>The code of the TinyLang block named <paramref name="name"/> (such as xpForLevel.tiny).</summary>
		public static string Script(string name) =>
			All().SingleOrDefault(b => b.name == name)?.code ?? throw new FileNotFoundException("No docs block is named " + name, name);

		public static IEnumerable<DocBlock> Tiny(string tag) =>
			All().Where(b => b.fence == "tiny" && b.check.Length > 0 && b.check[0] != "none" && (b.check.Length > 1 ? b.check[1] : "") == tag);

		public static ScriptKind Kind(DocBlock b) => b.check[0] switch
		{
			"method" => ScriptKind.Method,
			"coroutine" => ScriptKind.Coroutine,
			"observable" => ScriptKind.Observable,
			"event" => ScriptKind.Event,
			_ => throw new InvalidOperationException($"{b}: unknown kind '{b.check[0]}'"),
		};

		/// <summary>
		/// Compiles the block (no warnings allowed but unused variables) and, with <paramref name="run"/>, runs it:
		/// link rows and reference inputs get objects from <paramref name="makeHost"/> (by C# type), a method or observable
		/// must finish, a coroutine or event (broadcasting) must not fail during <paramref name="seconds"/> of 0.1 s ticks.
		/// Returns the problem, or null.
		/// </summary>
		public static string Check(DocBlock b, TinyLang lang, Func<Type, object> makeHost, bool run, float seconds = 30)
		{
			ScriptKind kind = Kind(b);
			CompiledScript script = CompiledScript.Compile(b.code, lang.Schema, new() { Kind = kind, WarnUnusedVariables = false }, out CompileResult r);
			if (r.Diagnostics.Count > 0 || script == null)
				return $"{b} does not compile as a {kind}:\n" + string.Join("\n", r.Diagnostics.Select(d => d.ToString()));
			if (!run) return null;

			Execution x = new(script);
			foreach (VariableSymbol v in script.variables)
				if (v.isRef && v.kind == VariableKind.Local)
					x.refs[v.name] = TinyScript.RefValue(lang, v.type, Host(v.type, makeHost));
			object[] inputs = script.inputs.Select(v => v.type.kind == TypeKind.Reference ? lang.ToRuntime(Host(v.type, makeHost)) : Execution.useDefault).ToArray();
			if (kind == ScriptKind.Event) x.Repeats = () => true;
			x.Start(inputs);
			if (kind == ScriptKind.Method || kind == ScriptKind.Observable)
			{
				x.RunToEnd();
				return x.Status == ExecutionStatus.Finished ? null : $"{b} did not finish: {x.Error}";
			}
			x.Advance();
			for (float t = 0; t < seconds && x.Status == ExecutionStatus.Running; t += 0.1f)
				x.Tick(0.1f);
			string problem = x.Status == ExecutionStatus.Failed ? $"{b} failed: {x.Error}" : null;
			x.Stop();
			return problem;
		}

		static object Host(TinyType t, Func<Type, object> makeHost)
		{
			if (t.kind == TypeKind.List || t.kind == TypeKind.Set)
				return Enumerable.Range(0, 3).Select(_ => Host(t.ElementType, makeHost)).ToList();
			return t.hostType is Type type ? makeHost(type) : null;
		}

		/// <summary>The C# blocks with a csharp check whose lines don't appear, in order and together, in their file. Indentation and blank lines are ignored.</summary>
		public static IEnumerable<string> CSharpMismatches()
		{
			string root = Root();
			foreach (DocBlock b in All().Where(b => b.check.Length > 0 && b.check[0] == "csharp"))
			{
				string path = Path.Combine(root, b.check[1]);
				if (!System.IO.File.Exists(path))
				{
					yield return $"{b}: {b.check[1]} not found";
					continue;
				}
				string[] file = Lines(System.IO.File.ReadAllText(path));
				string[] block = Lines(b.code);
				bool found = false;
				for (int i = 0; i + block.Length <= file.Length && !found; i++)
					found = block.Select((l, k) => file[i + k] == l).All(x => x);
				if (!found) yield return $"{b} is not in {b.check[1]}";
			}
		}

		static string[] Lines(string text) =>
			text.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
	}
}
