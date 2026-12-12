using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Tiny.Compiler;
using Tiny.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tiny
{
    /// <summary>A "link T name" object, or the items of a "link list&lt;T&gt; name" (set, map), matched by variable name.</summary>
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

        /// <summary>The C# value the core builds the link value from: the object, the items, or a Map's items by key text (a missing object is none).</summary>
        public object HostValue(TinyType type)
        {
            if (!type.IsCollection) return value ? value : null;
            List<object> list = items.Select(o => o ? (object)o : null).ToList();
            if (type.kind != TypeKind.Map) return list;
            Dictionary<string, object> map = new();
            for (int i = 0; i < list.Count; i++) map[i < keys.Count ? keys[i] ?? "" : ""] = list[i];
            return map;
        }
    }

    /// <summary>
    /// The serialized, Inspector-editable part shared by <see cref="TinyUnityMethod{TLang,TIn,TOut}"/> and
    /// <see cref="TinyUnityCoroutine{TLang,TIn,TOut}"/>: the code (its in / out rows are lines of it,
    /// like any other), the link objects and the breakpoints. It runs them on a core
    /// <see cref="TinyScript"/> it holds (<see cref="Script"/>): compiling, link values, breakpoints and
    /// the run state are the core's; this adds the Unity storage, the signature rows and logging.
    /// </summary>
    [Serializable]
    public abstract class TinyUnityScript : IRefProvider, ISerializationCallbackReceiver
    {
        [SerializeField, TextArea] internal string code = "";
        /// <summary>The objects of the code's "link T name" rows, by name.</summary>
        [SerializeField] internal List<TinyRef> refs = new();
        /// <summary>How many code lines the Inspector's code box shows.</summary>
        [SerializeField] internal int visibleLines = 8;
        /// <summary>The breakpoint lines (1-based): a run started in debug mode (RunDebug, the Inspector's ▶) pauses there.</summary>
        [SerializeField, HideInInspector] internal List<int> breakpoints = new();

        TinyScript _core;
        string _syncedCode;

        protected abstract TinyScript CreateScript();

        TinyScript Core
        {
            get
            {
                if (_core != null) return _core;
                _core = CreateScript();
                _core.RefProvider = this;
                _core.Ticker = TinyRunner.Ticker;
                return _core;
            }
        }

        /// <summary>The core script this field runs, with the field's code (rows added when it has none) and breakpoints.</summary>
        public TinyScript Script
        {
            get
            {
                TinyScript core = Core;
                if (!ReferenceEquals(_syncedCode, code))
                {
                    SyncRows(null);
                    core.Source = code;
                    _syncedCode = code;
                }
                if (core.Breakpoints != breakpoints) core.Breakpoints = breakpoints ??= new();
                return core;
            }
        }

        // The field is the handle of its one run.
        public bool IsRunning => Core.IsRunning;
        public bool IsPaused => Core.IsPaused;
        public bool IsDone => Core.IsDone;
        public float Progress => Core.Progress;

        /// <summary>Raised when the run's prog changes (the script sets prog, or a wait reports).</summary>
        public event Action<float> ProgressChanged
        {
            add => Core.ProgressChanged += value;
            remove => Core.ProgressChanged -= value;
        }

        public void Pause() => Core.Pause();
        public void Continue() => Core.Continue();
        public void Stop() => Core.Stop();

        public string Code
        {
            get => code;
            set => code = value ?? "";
        }

        /// <summary>How many code lines the Inspector shows.</summary>
        public int VisibleLines => visibleLines;

        public IReadOnlyList<TinyRef> Refs => refs;

        /// <summary>The breakpoint lines (1-based) a debug run pauses at.</summary>
        public IReadOnlyList<int> Breakpoints => breakpoints ??= new();

        // ---- Rows ---------------------------------------------------------------------------

        /// <summary>
        /// Gives code that has no in / out row yet one generated line per row of the C# signature, at
        /// its start ("in float attack = 0"). A row is named after the field's tuple element; a single
        /// (non-tuple) value is named "input" / "result"; an unnamed tuple element in1 / out1. Code that
        /// already has a row is never touched: the rows are the code's own lines, matched to the
        /// signature by order. Returns true when the code changed.
        /// </summary>
        public bool SyncRows(MemberInfo field)
        {
            if (!RowsNeedSync(field)) return false;
            Core.TryGetSignature(out TinyType[] ins, out TinyType[] outs, out _);
            code = GeneratedRows(field, ins, outs) + (code ?? "");
            return true;
        }

        /// <summary>Whether <see cref="SyncRows(MemberInfo)"/> would change anything (it changes nothing itself).</summary>
        public bool RowsNeedSync(MemberInfo field)
        {
            if (!Core.TryGetSignature(out TinyType[] ins, out TinyType[] outs, out _)) return false;
            return ins.Length + outs.Length > 0 && !HasRowLines(code);
        }

        string GeneratedRows(MemberInfo field, TinyType[] ins, TinyType[] outs)
        {
            TupleShape inShape = Core.InputShape, outShape = Core.OutputShape;
            TupleShape.ReadNames(field, inShape, outShape, out string[] inNames, out string[] outNames);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < ins.Length; i++)
                AppendRow(sb, "in", ins[i].name, inNames[i] ?? (inShape.isTuple ? "in" + (i + 1) : "input"), DefaultLiteral(ins[i]));
            for (int i = 0; i < outs.Length; i++)
                AppendRow(sb, "out", outs[i].name, outNames[i] ?? (outShape.isTuple ? "out" + (i + 1) : "result"), DefaultLiteral(outs[i]));
            return sb.ToString();
        }

        static void AppendRow(StringBuilder sb, string side, string typeName, string name, string value)
        {
            sb.Append(side).Append(' ').Append(typeName).Append(' ').Append(string.IsNullOrEmpty(name) ? "_" : name);
            if (!string.IsNullOrWhiteSpace(value)) sb.Append(" = ").Append(value.Replace('\n', ' ').Replace('\r', ' '));
            sb.Append('\n');
        }

        /// <summary>Whether a line of the code starts with "in" or "out" followed by a name (after its indentation).</summary>
        public static bool HasRowLines(string code)
        {
            if (string.IsNullOrEmpty(code)) return false;
            foreach (string line in code.Split('\n'))
            {
                string t = line.TrimStart();
                if (StartsRow(t, "in") || StartsRow(t, "out")) return true;
            }
            return false;
        }

        static bool StartsRow(string line, string keyword)
        {
            if (!line.StartsWith(keyword, StringComparison.Ordinal) || line.Length == keyword.Length || !char.IsWhiteSpace(line[keyword.Length])) return false;
            string rest = line.Substring(keyword.Length).TrimStart();
            return rest.Length > 0 && (char.IsLetter(rest[0]) || rest[0] == '_');
        }

        /// <summary>The literal of default(T) for a row, or "" when the type has none (the row then has no "= value").</summary>
        public static string DefaultLiteral(TinyType t)
        {
            switch (t.kind)
            {
                case TypeKind.Bool: return "false";
                case TypeKind.Int:
                case TypeKind.Float: return "0";
                case TypeKind.String: return "\"\"";
                case TypeKind.Enum: return t.name + "." + t.EnumNames[0];
                                case TypeKind.Value:
                    ConstructorSymbol ctor = NumericConstructor(t, -1);
                    return ctor == null ? "" : "(" + string.Join(", ", Enumerable.Repeat("0", ctor.parameters.Length)) + ")";
                default: return "";
            }
        }

        /// <summary>
        /// A constructor of a value type that takes only int / float (the one with <paramref name="count"/>
        /// parameters, or the first when count is -1), or null. Such a type is written and edited as numbers.
        /// </summary>
        public static ConstructorSymbol NumericConstructor(TinyType t, int count)
        {
            if (t == null || t.kind != TypeKind.Value) return null;
            foreach (ConstructorSymbol c in t.Constructors)
                if ((count < 0 || c.parameters.Length == count) && c.parameters.All(p => p.IsNumeric)) return c;
            return null;
        }

        // ---- Older saves ---------------------------------------------------------------------

        void ISerializationCallbackReceiver.OnBeforeSerialize() { }

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            // Loading may replace the list: a run in progress reads the current one.
            if (_core != null) _core.Breakpoints = breakpoints ??= new();
        }

        // ---- Running ------------------------------------------------------------------------

        bool IRefProvider.TryGetRef(string name, TinyType type, out object value)
        {
            TinyRef r = refs?.Find(x => x.name == name);
            value = r?.HostValue(type);
            return r != null;
        }

        /// <summary>
        /// Hands the started run, unless it has ended, to the <see cref="TinyRunner"/>: <paramref name="owner"/>
        /// gates it (destroyed stops it, disabled holds it) and a runtime error is logged when it ends.
        /// </summary>
        public void Track(Object owner)
        {
            TinyScript core = Core;
            if (core.Status == ExecutionStatus.Failed && core.Error != null) Debug.LogError(core.RuntimeProblem(), owner);
            TinyRunner.Track(core.Execution, owner, ended =>
            {
                if (ended.Status == ExecutionStatus.Failed && ended.Error != null) Debug.LogError(core.RuntimeProblem(), owner);
            });
        }

        /// <summary>Runs <paramref name="start"/>; a compile error is logged (with <paramref name="context"/>) instead of thrown. Returns false then.</summary>
        protected static bool TryStart(Action start, Object context)
        {
            try
            {
                start();
                return true;
            }
            catch (InvalidOperationException e)
            {
                Debug.LogError(e.Message, context);
                return false;
            }
        }
    }
}
