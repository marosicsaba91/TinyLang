using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Tiny.Compiler;
using Tiny.Runtime;
using UnityEngine;
using UnityEngine.Serialization;
using Object = UnityEngine.Object;

namespace Tiny
{
    /// <summary>One [In] or [Out] row: its name and default value as written, matched to the C# signature by position.</summary>
    [Serializable]
    public sealed class TinyRow
    {
        public string name;
        /// <summary>The default value's literal text ("3", "(1, 0)", "true"...). Ignored for @Ref rows.</summary>
        public string value;
        /// <summary>The test object of an [In] @Ref row (the Inspector ▶ uses it).</summary>
        public Object reference;
        /// <summary>The TinyLang type the row was made for; a change resets the row.</summary>
        public string typeName;
    }

    /// <summary>A "T name = @Ref" object, matched by variable name.</summary>
    [Serializable]
    public sealed class TinyRef
    {
        public string name;
        public Object value;
        /// <summary>The declared type, kept so an orphan can be restored as a line.</summary>
        public string typeName;
    }

    /// <summary>
    /// The non-generic, serialized part shared by <see cref="UniMethod{TLang,TIn,TOut}"/> and
    /// <see cref="UniCoroutine{TLang,TIn,TOut}"/>: the code, the signature rows and the @Ref
    /// objects. Compiling, the cached script and the last run come from the core <see cref="TinyScript"/>.
    /// </summary>
    [Serializable]
    public abstract class TinyScriptField : TinyScript
    {
        [SerializeField, TextArea] internal string code = "";
        [SerializeField] internal List<TinyRow> inputs = new();
        [SerializeField] internal List<TinyRow> outputs = new();
        [SerializeField, FormerlySerializedAs("uniRefs")] internal List<TinyRef> refs = new();
        /// <summary>How many code lines the Inspector's code box shows.</summary>
        [SerializeField] internal int visibleLines = 8;

        public string Code
        {
            get => code;
            set => code = value ?? "";
        }

        /// <summary>How many code lines the Inspector shows.</summary>
        public int VisibleLines => visibleLines;

        public IReadOnlyList<TinyRow> Inputs => inputs;
        public IReadOnlyList<TinyRow> Outputs => outputs;
        public IReadOnlyList<TinyRef> Refs => refs;

        /// <summary>
        /// Makes the rows match the C# signature, by position: keeps a row's name and value while its type
        /// still matches, otherwise resets it. A new row is named after the field's tuple element; a
        /// single (non-tuple) value is named "input" / "result"; an unnamed tuple element in1 / out1.
        /// The names are only defaults: rename the rows in the Inspector, they are matched by position.
        /// Returns true when something changed.
        /// </summary>
        public bool SyncRows(MemberInfo field) => SyncRows(field, true);

        /// <summary>Whether <see cref="SyncRows(MemberInfo)"/> would change anything (it changes nothing itself).</summary>
        public bool RowsNeedSync(MemberInfo field) => SyncRows(field, false);

        bool SyncRows(MemberInfo field, bool apply)
        {
            if (!TryGetSignature(out TinyType[] ins, out TinyType[] outs, out _)) return false;
            TupleShape.ReadNames(field, InputShape, OutputShape, out string[] inNames, out string[] outNames);
            bool changed = SyncSide(apply ? (inputs ??= new()) : Copy(inputs), ins, inNames, InputShape.IsTuple ? null : "input", "in");
            changed |= SyncSide(apply ? (outputs ??= new()) : Copy(outputs), outs, outNames, OutputShape.IsTuple ? null : "result", "out");
            return changed;
        }

        static List<TinyRow> Copy(List<TinyRow> rows)
        {
            var copy = new List<TinyRow>();
            if (rows != null)
                foreach (TinyRow r in rows)
                    copy.Add(new()
                        { name = r.name, value = r.value, reference = r.reference, typeName = r.typeName });
            return copy;
        }

        /// <param name="singleName">The name of the one row of a non-tuple value, or null for a tuple.</param>
        static bool SyncSide(List<TinyRow> rows, TinyType[] types, string[] names, string singleName, string prefix)
        {
            bool changed = false;
            while (rows.Count > types.Length)
            {
                rows.RemoveAt(rows.Count - 1);
                changed = true;
            }
            for (int i = 0; i < types.Length; i++)
            {
                if (i >= rows.Count)
                {
                    rows.Add(new());
                    changed = true;
                }
                TinyRow row = rows[i];
                if (row.typeName != types[i].Name)
                {
                    row.typeName = types[i].Name;
                    row.name = names[i] ?? singleName ?? prefix + (i + 1);
                    row.value = DefaultLiteral(types[i]);
                    row.reference = null;
                    changed = true;
                }
                else if (names[i] != null && row.name == prefix + (i + 1))
                {
                    // A row made without the field's names (in code, before the Inspector saw it) adopts them.
                    row.name = names[i];
                    changed = true;
                }
            }
            return changed;
        }

        /// <summary>The literal of default(T) for a row, or "" when the type has none (the row then has no "= value").</summary>
        public static string DefaultLiteral(TinyType t)
        {
            switch (t.Kind)
            {
                case TypeKind.Bool: return "false";
                case TypeKind.Int:
                case TypeKind.Float: return "0";
                case TypeKind.String: return "\"\"";
                case TypeKind.Vector2: return "(0, 0)";
                case TypeKind.Vector3: return "(0, 0, 0)";
                case TypeKind.Reference: return "@Ref";
                default: return "";
            }
        }

        // ---- Source and compiling -----------------------------------------------------------

        /// <summary>
        /// The text that is compiled: one generated line per row ("[In] Vector2 hitDir = (1, 0)"), then
        /// the code. <paramref name="headerLines"/> is how many lines come before the code.
        /// </summary>
        public static string BuildSource(IReadOnlyList<TinyRow> ins, IReadOnlyList<TinyRow> outs, string code, out int headerLines)
        {
            var sb = new StringBuilder();
            headerLines = 0;
            AppendRows(sb, "[In]", ins, ref headerLines);
            AppendRows(sb, "[Out]", outs, ref headerLines);
            sb.Append(code ?? "");
            return sb.ToString();
        }

        static void AppendRows(StringBuilder sb, string side, IReadOnlyList<TinyRow> rows, ref int lines)
        {
            if (rows == null) return;
            foreach (TinyRow r in rows)
            {
                sb.Append(side).Append(' ').Append(r.typeName).Append(' ').Append(string.IsNullOrEmpty(r.name) ? "_" : r.name);
                string v = r.value;
                if (r.typeName != null && IsReferenceRow(r)) v = "@Ref";
                if (!string.IsNullOrWhiteSpace(v)) sb.Append(" = ").Append(v.Replace('\n', ' ').Replace('\r', ' '));
                sb.Append('\n');
                lines++;
            }
        }

        static bool IsReferenceRow(TinyRow r) => r.value == "@Ref";

        // ---- Running ------------------------------------------------------------------------

        /// <summary>
        /// Hands a started coroutine run to the <see cref="TinyRunner"/>. Unless it is paused, it runs at
        /// once until its first wait. A runtime error is logged when the run ends.
        /// </summary>
        public void StartTicking(Execution run, Object owner)
        {
            TinyRunner.Register(run, owner, ended =>
            {
                if (ended.Status != ExecutionStatus.Failed || ended.Error == null) return;
                Debug.LogError(RuntimeProblem(ended), owner);
            });
            if (!run.IsPaused) TinyRunner.TickRun(run, 0);
        }

        public override string BuildSource(out int headerLines) => BuildSource(inputs, outputs, code, out headerLines);

        protected override void BeforeCompile(TinyType[] inputTypes, TinyType[] outputTypes)
        {
            if (inputs == null || outputs == null || inputs.Count != inputTypes.Length || outputs.Count != outputTypes.Length) SyncRows(null);
        }

        protected override void FillRefs(Execution run)
        {
            if (refs == null) return;
            foreach (TinyRef r in refs)
                if (!string.IsNullOrEmpty(r.name) && r.value != null) run.Refs[r.name] = r.value;
        }

        /// <summary>The [In] values for an Inspector run: test objects for @Ref rows, the row defaults otherwise.</summary>
        public object[] EditorInputs(CompiledScript script)
        {
            var values = new object[script.Inputs.Count];
            for (int i = 0; i < values.Length; i++)
            {
                TinyRow row = i < inputs.Count ? inputs[i] : null;
                values[i] = row != null && script.Inputs[i].Type.Kind == TypeKind.Reference
                    ? (row.reference == null ? null : (object)row.reference)
                    : Execution.UseDefault;
            }
            return values;
        }

        internal void LogCompileProblem(Object context)
        {
            string problem = CompileProblem();
            if (problem != null) Debug.LogError(problem, context);
        }
    }
}
