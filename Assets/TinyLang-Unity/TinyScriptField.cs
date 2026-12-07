using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Tiny.Compiler;
using Tiny.Runtime;
using UnityEngine;
using UnityEngine.Serialization;
using Object = UnityEngine.Object;

namespace Tiny
{
    /// <summary>
    /// An [In] / [Out] row as older versions saved it, apart from the code. Only read once, when such a
    /// field is loaded: its rows become lines at the start of the code (see <see cref="TinyScriptField"/>).
    /// </summary>
    [Serializable]
    public sealed class TinyRow
    {
        public string name;
        public string value;
        public string typeName;
    }

    /// <summary>A "[Ref] T name" object, or the items of a "[Ref] List&lt;T&gt; name" (Set, Map), matched by variable name.</summary>
    [Serializable]
    public sealed class TinyRef
    {
        public string name;
        public Object value;
        /// <summary>The declared type, kept so an orphan can be restored as a line.</summary>
        public string typeName;
        /// <summary>A List's or Set's items, a Map's values.</summary>
        public List<Object> items = new();
        /// <summary>A Map's keys as text, one per item: a string, an int, or an enum value's name.</summary>
        public List<string> keys = new();

        /// <summary>The object, or a new collection of the items (a missing object is none).</summary>
        internal object Build(TinyType type)
        {
            if (!type.IsCollection) return value;
            object made = Collections.Create(type);
            for (int i = 0; i < items.Count; i++)
            {
                object item = RuntimeValues.Fits(items[i] ? items[i] : null, type.ElementType, out object fitted) ? fitted : null;
                switch (made)
                {
                    case IList list: list.Add(item); break;
                    case IDictionary map: map[Key(type.KeyType, i < keys.Count ? keys[i] : null)] = item; break;
                    default: Collections.AddToSet(made, item); break;
                }
            }
            return made;
        }

        /// <summary>A Map key from its text: the string, the int (0 if it isn't one), the enum value (the first if the name is gone).</summary>
        internal static object Key(TinyType type, string text)
        {
            switch (type.Kind)
            {
                case TypeKind.Int: return int.TryParse(text, out int i) ? i : 0;
                case TypeKind.Enum: return type.EnumValues[Math.Max(0, Array.IndexOf(type.EnumNames, text))];
                default: return text ?? "";
            }
        }

        internal static string KeyText(TinyType type, object key) =>
            type.Kind == TypeKind.Enum ? type.EnumNames[Array.IndexOf(type.EnumValues, key)] : Convert.ToString(key, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The non-generic, serialized part shared by <see cref="UniMethod{TLang,TIn,TOut}"/> and
    /// <see cref="UniCoroutine{TLang,TIn,TOut}"/>: the code (its [In] / [Out] rows are lines of it, like
    /// any other) and the [Ref] objects. Compiling, the cached script and the last run come from the
    /// core <see cref="TinyScript"/>.
    /// </summary>
    [Serializable]
    public abstract class TinyScriptField : TinyScript, ISerializationCallbackReceiver
    {
        [SerializeField, TextArea] internal string code = "";
        /// <summary>Rows saved apart from the code by older versions; moved into the code on load, then empty.</summary>
        [SerializeField, HideInInspector] internal List<TinyRow> inputs = new();
        [SerializeField, HideInInspector] internal List<TinyRow> outputs = new();
        /// <summary>The objects of the code's "[Ref] T name" rows, by name.</summary>
        [SerializeField, FormerlySerializedAs("uniRefs")] internal List<TinyRef> refs = new();
        /// <summary>How many code lines the Inspector's code box shows.</summary>
        [SerializeField] internal int visibleLines = 8;
        /// <summary>The breakpoint lines (1-based): a run started in debug mode (RunDebug, the Inspector's ▶) pauses there.</summary>
        [SerializeField, HideInInspector] internal List<int> breakpoints = new();

        public string Code
        {
            get => code;
            set => code = value ?? "";
        }

        /// <summary>How many code lines the Inspector shows.</summary>
        public int VisibleLines => visibleLines;

        public IReadOnlyList<TinyRef> Refs => refs;

        // ---- Rows ---------------------------------------------------------------------------

        /// <summary>
        /// Gives code that has no [In] / [Out] row yet one generated line per row of the C# signature, at
        /// its start ("[In] float attack = 0"). A row is named after the field's tuple element; a single
        /// (non-tuple) value is named "input" / "result"; an unnamed tuple element in1 / out1. Code that
        /// already has a row is never touched: the rows are the code's own lines, matched to the
        /// signature by order. Returns true when the code changed.
        /// </summary>
        public bool SyncRows(MemberInfo field)
        {
            if (!RowsNeedSync(field)) return false;
            TryGetSignature(out TinyType[] ins, out TinyType[] outs, out _);
            code = GeneratedRows(field, ins, outs) + (code ?? "");
            return true;
        }

        /// <summary>Whether <see cref="SyncRows(MemberInfo)"/> would change anything (it changes nothing itself).</summary>
        public bool RowsNeedSync(MemberInfo field)
        {
            if (!TryGetSignature(out TinyType[] ins, out TinyType[] outs, out _)) return false;
            return ins.Length + outs.Length > 0 && !HasRowLines(code);
        }

        string GeneratedRows(MemberInfo field, TinyType[] ins, TinyType[] outs)
        {
            TupleShape.ReadNames(field, InputShape, OutputShape, out string[] inNames, out string[] outNames);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < ins.Length; i++)
                AppendRow(sb, "[In]", ins[i].Name, inNames[i] ?? (InputShape.isTuple ? "in" + (i + 1) : "input"), DefaultLiteral(ins[i]));
            for (int i = 0; i < outs.Length; i++)
                AppendRow(sb, "[Out]", outs[i].Name, outNames[i] ?? (OutputShape.isTuple ? "out" + (i + 1) : "result"), DefaultLiteral(outs[i]));
            return sb.ToString();
        }

        static void AppendRow(StringBuilder sb, string side, string typeName, string name, string value)
        {
            sb.Append(side).Append(' ').Append(typeName).Append(' ').Append(string.IsNullOrEmpty(name) ? "_" : name);
            if (!string.IsNullOrWhiteSpace(value)) sb.Append(" = ").Append(value.Replace('\n', ' ').Replace('\r', ' '));
            sb.Append('\n');
        }

        /// <summary>Whether a line of the code starts with "[In" or "[Out" (after its indentation).</summary>
        public static bool HasRowLines(string code)
        {
            if (string.IsNullOrEmpty(code)) return false;
            foreach (string line in code.Split('\n'))
            {
                string t = line.TrimStart();
                if (t.StartsWith("[In", StringComparison.Ordinal) || t.StartsWith("[Out", StringComparison.Ordinal)) return true;
            }
            return false;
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
                case TypeKind.Enum: return t.Name + "." + t.EnumNames[0];
                                case TypeKind.Value:
                    ConstructorSymbol ctor = NumericConstructor(t, -1);
                    return ctor == null ? "" : "(" + string.Join(", ", Enumerable.Repeat("0", ctor.Parameters.Length)) + ")";
                default: return "";
            }
        }

        /// <summary>
        /// A constructor of a value type that takes only int / float (the one with <paramref name="count"/>
        /// parameters, or the first when count is -1), or null. Such a type is written and edited as numbers.
        /// </summary>
        public static ConstructorSymbol NumericConstructor(TinyType t, int count)
        {
            if (t == null || t.Kind != TypeKind.Value) return null;
            foreach (ConstructorSymbol c in t.Constructors)
                if ((count < 0 || c.Parameters.Length == count) && c.Parameters.All(p => p.IsNumeric)) return c;
            return null;
        }

        // ---- Older saves ---------------------------------------------------------------------

        void ISerializationCallbackReceiver.OnBeforeSerialize() { }

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            MoveSavedRowsIntoCode();
            // Loading may replace the list: a run in progress reads the current one.
            if (LastRun != null) LastRun.Breakpoints = BreakpointLines;
        }

        /// <summary>
        /// Older versions saved the rows apart from the code. Their rows become lines at the start of the
        /// code ([In] rows first, then [Out]); an [In] row's old "@Ref" value is dropped (such inputs come from C# only).
        /// </summary>
        internal void MoveSavedRowsIntoCode()
        {
            if ((inputs == null || inputs.Count == 0) && (outputs == null || outputs.Count == 0)) return;
            StringBuilder sb = new StringBuilder();
            if (inputs != null)
                foreach (TinyRow r in inputs) AppendRow(sb, "[In]", r.typeName, r.name, r.value == "@Ref" ? "" : r.value);
            if (outputs != null)
                foreach (TinyRow r in outputs) AppendRow(sb, "[Out]", r.typeName, r.name, r.value);
            code = sb + (code ?? "");
            inputs?.Clear();
            outputs?.Clear();
        }

        // ---- Source and compiling -----------------------------------------------------------

        public override string BuildSource() => code ?? "";

        protected override void BeforeCompile(TinyType[] inputTypes, TinyType[] outputTypes) => SyncRows(null);

        protected override ICollection<int> BreakpointLines => breakpoints ??= new();

        /// <summary>The breakpoint lines (1-based) a debug run pauses at.</summary>
        public IReadOnlyList<int> Breakpoints => BreakpointLines as List<int>;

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

        protected override void FillRefs(Execution run)
        {
            if (refs == null) return;
            foreach (VariableSymbol v in run.Program.variables)
            {
                if (!v.IsRef || v.Kind != VariableKind.Local) continue;
                TinyRef r = refs.Find(x => x.name == v.Name);
                if (r != null) run.refs[v.Name] = r.Build(v.Type);
            }
        }

        internal void LogCompileProblem(Object context)
        {
            string problem = CompileProblem();
            if (problem != null) Debug.LogError(problem, context);
        }
    }
}
