using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Tiny.Compiler;
using Tiny.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tiny
{
    /// <summary>
    /// Names the [In] / [Out] rows of a reusable subclass, whose tuple names C# doesn't keep:
    /// <c>[TinyRowNames(In = new[] { "dir", "crit" }, Out = new[] { "damage" })]</c>.
    /// Put it on the subclass or on the field.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Field)]
    public sealed class TinyRowNamesAttribute : Attribute
    {
        public string[] In;
        public string[] Out;
    }

    /// <summary>One [In] or [Out] row: its name and default value as written, matched to the C# signature by position.</summary>
    [Serializable]
    public sealed class TinyRow
    {
        public string name;
        /// <summary>The default value's literal text ("3", "(1, 0)", "true"...). Ignored for @UniRef rows.</summary>
        public string value;
        /// <summary>The test object of an [In] @UniRef row (the Inspector ▶ uses it).</summary>
        public Object reference;
        /// <summary>The TinyLang type the row was made for; a change resets the row.</summary>
        public string typeName;
        /// <summary>The type has no literal (a registered value type): the row has no "= value" part.</summary>
        public bool noValue;
    }

    /// <summary>A "T name = @UniRef" object, matched by variable name.</summary>
    [Serializable]
    public sealed class TinyUniRef
    {
        public string name;
        public Object value;
        /// <summary>The declared type, kept so an orphan can be restored as a line.</summary>
        public string typeName;
    }

    /// <summary>
    /// The non-generic, serialized part shared by <see cref="TinyMethod{TLang,TIn,TOut}"/> and
    /// <see cref="TinyCoroutine{TLang,TIn,TOut}"/>: the code, the signature rows and the @UniRef
    /// objects. It also caches the compiled script and keeps the last run for the Inspector.
    /// </summary>
    [Serializable]
    public abstract class TinyScriptField
    {
        [SerializeField, TextArea] internal string code = "";
        [SerializeField] internal List<TinyRow> inputs = new List<TinyRow>();
        [SerializeField] internal List<TinyRow> outputs = new List<TinyRow>();
        [SerializeField] internal List<TinyUniRef> uniRefs = new List<TinyUniRef>();
        /// <summary>How many code lines the Inspector's code box shows.</summary>
        [SerializeField] internal int visibleLines = 8;

        [NonSerialized] string _compiledSource;
        [NonSerialized] CompileResult _compileResult;
        [NonSerialized] CompiledScript _compiled;
        [NonSerialized] string _signatureError;
        [NonSerialized] Execution _execution;
        [NonSerialized] CompiledScript _executionScript;

        public abstract Type LanguageType { get; }
        public abstract Type InputType { get; }
        public abstract Type OutputType { get; }
        public abstract ScriptKind Kind { get; }

        public string Code
        {
            get => code;
            set => code = value ?? "";
        }

        /// <summary>How many code lines the Inspector shows.</summary>
        public int VisibleLines => visibleLines;

        public TinyLang Language => TinyLang.Get(LanguageType);
        public TupleShape InputShape => TupleShape.Of(InputType);
        public TupleShape OutputShape => TupleShape.Of(OutputType);
        public IReadOnlyList<TinyRow> Inputs => inputs;
        public IReadOnlyList<TinyRow> Outputs => outputs;
        public IReadOnlyList<TinyUniRef> UniRefs => uniRefs;

        /// <summary>The last run (from game code or the Inspector), or null.</summary>
        public Execution LastRun => _execution;

        // ---- Signature ----------------------------------------------------------------------

        /// <summary>
        /// The TinyLang types of the rows, from the C# signature. Returns false (with a message) when
        /// a type is not registered in the language, or the tuple is too long.
        /// </summary>
        public bool TryGetSignature(out TinyType[] inputTypes, out TinyType[] outputTypes, out string error)
        {
            inputTypes = outputTypes = null;
            error = null;
            try
            {
                TinyLang lang = Language;
                LanguageSchema unused = lang.Schema;
                if (InputShape.Error != null) { error = "[In]: " + InputShape.Error; return false; }
                if (OutputShape.Error != null) { error = "[Out]: " + OutputShape.Error; return false; }
                inputTypes = Map(lang, InputShape, "[In]", ref error);
                outputTypes = Map(lang, OutputShape, "[Out]", ref error);
                return error == null;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }

        static TinyType[] Map(TinyLang lang, TupleShape shape, string side, ref string error)
        {
            var result = new TinyType[shape.Count];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = lang.FindType(shape.ElementTypes[i]);
                if (result[i] == null && error == null)
                    error = $"{side} type {shape.ElementTypes[i].Name} is not registered in {lang.DisplayName}";
                else if (result[i] == TinyType.Task && error == null)
                    error = $"{side} can't be a task";
            }
            return result;
        }

        /// <summary>
        /// Makes the rows match the C# signature, by position: keeps a row's name and value while its type
        /// still matches, otherwise resets it (name from the field's tuple names, or in1 / out1).
        /// Returns true when something changed.
        /// </summary>
        public bool SyncRows(MemberInfo field) => SyncRows(field, true);

        /// <summary>
        /// Gives every TinyLang field of <paramref name="owner"/> (a component, a ScriptableObject...) its
        /// row names from the C# field, as the Inspector does. Call it from OnValidate / Awake when the
        /// script runs before the Inspector has shown the fields (for example code set in a field initializer).
        /// </summary>
        public static void SyncRows(object owner)
        {
            if (owner == null) return;
            for (Type t = owner.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (typeof(TinyScriptField).IsAssignableFrom(f.FieldType) && f.GetValue(owner) is TinyScriptField field)
                        field.SyncRows(f);
        }

        /// <summary>Whether <see cref="SyncRows(MemberInfo)"/> would change anything (it changes nothing itself).</summary>
        public bool RowsNeedSync(MemberInfo field) => SyncRows(field, false);

        bool SyncRows(MemberInfo field, bool apply)
        {
            if (!TryGetSignature(out TinyType[] ins, out TinyType[] outs, out _)) return false;
            TupleShape.ReadNames(field, InputShape, OutputShape, out string[] inNames, out string[] outNames);
            var names = field?.GetCustomAttribute<TinyRowNamesAttribute>() ?? GetType().GetCustomAttribute<TinyRowNamesAttribute>(true);
            if (names != null)
            {
                Fill(inNames, names.In);
                Fill(outNames, names.Out);
            }
            bool changed = SyncSide(apply ? (inputs ??= new List<TinyRow>()) : Copy(inputs), ins, inNames, "in");
            changed |= SyncSide(apply ? (outputs ??= new List<TinyRow>()) : Copy(outputs), outs, outNames, "out");
            return changed;
        }

        static List<TinyRow> Copy(List<TinyRow> rows)
        {
            var copy = new List<TinyRow>();
            if (rows != null)
                foreach (TinyRow r in rows)
                    copy.Add(new TinyRow { name = r.name, value = r.value, reference = r.reference, typeName = r.typeName });
            return copy;
        }

        static void Fill(string[] target, string[] source)
        {
            if (source == null) return;
            for (int i = 0; i < target.Length && i < source.Length; i++)
                if (target[i] == null) target[i] = source[i];
        }

        static bool SyncSide(List<TinyRow> rows, TinyType[] types, string[] names, string prefix)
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
                    rows.Add(new TinyRow());
                    changed = true;
                }
                TinyRow row = rows[i];
                bool noValue = DefaultLiteral(types[i]) == "";
                if (row.noValue != noValue)
                {
                    row.noValue = noValue;
                    changed = true;
                }
                if (row.typeName != types[i].Name)
                {
                    row.typeName = types[i].Name;
                    row.name = names[i] ?? prefix + (i + 1);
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
                case TypeKind.Reference: return "@UniRef";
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
                sb.Append(RowPrefix(side, r)).Append(r.name ?? "");
                if (!r.noValue) sb.Append(" = ").Append(IsReferenceRow(r) ? "@UniRef" : (r.value ?? "").Replace('\n', ' ').Replace('\r', ' '));
                sb.Append('\n');
                lines++;
            }
        }

        /// <summary>The locked start of a row's line: "[In] Vector2 ".</summary>
        static string RowPrefix(string side, TinyRow r) => side + " " + r.typeName + " ";

        /// <summary>
        /// Splits an edit of the Inspector's single text (rows, then code) into row names, row values
        /// and code. In a row line only the name and the default value may change (an @UniRef value
        /// stays @UniRef); the side, the type, the " = " and the line breaks are locked, and an edit may
        /// not touch the rows and the code at once. Returns false (the edit is to be rejected) otherwise.
        /// </summary>
        public static bool TrySplitEdit(string before, string after, IReadOnlyList<TinyRow> ins, IReadOnlyList<TinyRow> outs,
            out string[] names, out string[] values, out string code)
        {
            int rowCount = (ins?.Count ?? 0) + (outs?.Count ?? 0);
            names = new string[rowCount];
            values = new string[rowCount];
            code = null;
            before = before ?? "";
            after = after ?? "";

            // Where the rows end in the old text.
            int headerChars = 0;
            for (int k = 0, line = 0; line < rowCount && k < before.Length; k++)
                if (before[k] == '\n') { line++; headerChars = k + 1; }

            // The changed range (common prefix and suffix).
            int prefix = 0;
            while (prefix < before.Length && prefix < after.Length && before[prefix] == after[prefix]) prefix++;
            int suffix = 0;
            while (suffix < before.Length - prefix && suffix < after.Length - prefix &&
                   before[before.Length - 1 - suffix] == after[after.Length - 1 - suffix]) suffix++;

            if (prefix >= headerChars)
            {
                // Only the code changed.
                code = after.Substring(headerChars);
                for (int i = 0; i < rowCount; i++)
                {
                    TinyRow r = i < (ins?.Count ?? 0) ? ins[i] : outs[i - (ins?.Count ?? 0)];
                    names[i] = r.name;
                    values[i] = r.value;
                }
                return true;
            }
            if (before.Length - suffix > headerChars) return false; // rows and code at once

            string[] lines = after.Split('\n');
            if (lines.Length < rowCount + 1) return false;
            int newHeaderChars = 0;
            for (int i = 0; i < rowCount; i++) newHeaderChars += lines[i].Length + 1;
            if (after.Substring(newHeaderChars) != before.Substring(headerChars)) return false; // a line break moved

            for (int i = 0; i < rowCount; i++)
            {
                bool isIn = i < (ins?.Count ?? 0);
                TinyRow r = isIn ? ins[i] : outs[i - ins.Count];
                string line = lines[i];
                string start = RowPrefix(isIn ? "[In]" : "[Out]", r);
                if (!line.StartsWith(start, StringComparison.Ordinal)) return false;
                string rest = line.Substring(start.Length);
                if (r.noValue)
                {
                    if (rest.IndexOf(' ') >= 0 || rest.IndexOf('=') >= 0) return false;
                    names[i] = rest;
                    values[i] = r.value;
                    continue;
                }
                int eq = rest.IndexOf(" = ", StringComparison.Ordinal);
                if (eq < 0) return false;
                string name = rest.Substring(0, eq);
                string value = rest.Substring(eq + 3);
                if (name.IndexOf(' ') >= 0 || name.IndexOf('=') >= 0) return false;
                if (IsReferenceRow(r) && value != "@UniRef") return false;
                names[i] = name;
                values[i] = IsReferenceRow(r) ? r.value : value;
            }
            code = before.Substring(headerChars);
            return true;
        }

        static bool IsReferenceRow(TinyRow r) => r.value == "@UniRef";

        public CompileOptions MakeOptions(TinyType[] ins, TinyType[] outs) =>
            new CompileOptions { Kind = Kind, ExpectedInputs = ins, ExpectedOutputs = outs };

        /// <summary>
        /// Compiles the current code and rows (cached until they change). Returns null when the
        /// signature can't be used or the code has errors; see <see cref="LastCompileResult"/> and
        /// <see cref="SignatureError"/>.
        /// </summary>
        public CompiledScript GetCompiled()
        {
            if (!TryGetSignature(out TinyType[] ins, out TinyType[] outs, out string error))
            {
                _signatureError = error;
                _compiled = null;
                _lastGood = null;
                _compileResult = null;
                _compiledSource = null;
                return null;
            }
            _signatureError = null;
            if (inputs == null || outputs == null || inputs.Count != ins.Length || outputs.Count != outs.Length) SyncRows(null);
            string source = BuildSource(inputs, outputs, code, out _);
            if (source == _compiledSource && _compileResult != null) return _compiled;
            _compiledSource = source;
            _compiled = CompiledScript.Compile(source, Language.Schema, MakeOptions(ins, outs), out _compileResult);
            if (_compiled != null) _lastGood = _compiled;
            return _compiled;
        }

        [NonSerialized] CompiledScript _lastGood;
        [NonSerialized] string _warnedSource;

        /// <summary>The last version of the code that compiled (with the current signature), or null.</summary>
        public CompiledScript LastGood
        {
            get
            {
                if (_lastGood == null || !TryGetSignature(out TinyType[] ins, out TinyType[] outs, out _)) return null;
                if (_lastGood.Inputs.Count != ins.Length || _lastGood.Outputs.Count != outs.Length) return null;
                for (int i = 0; i < ins.Length; i++) if (_lastGood.Inputs[i].Type != ins[i]) return null;
                for (int i = 0; i < outs.Length; i++) if (_lastGood.Outputs[i].Type != outs[i]) return null;
                return _lastGood;
            }
        }

        /// <summary>
        /// What runs: the current code, or, while it doesn't compile (typically in the middle of an
        /// edit), the last version that did. Null when nothing ever compiled.
        /// </summary>
        public CompiledScript GetRunnable() => GetCompiled() ?? LastGood;

        /// <summary>For game-code runs: the runnable version, logging once per broken text when the last good one stands in.</summary>
        protected CompiledScript GetRunnableForRun(Object context)
        {
            CompiledScript current = GetCompiled();
            if (current != null) return current;
            CompiledScript fallback = LastGood;
            if (fallback == null)
            {
                LogCompileProblem(context);
                return null;
            }
            if (_warnedSource != _compiledSource)
            {
                _warnedSource = _compiledSource;
                BuildSource(inputs, outputs, code, out int header);
                foreach (Diagnostic d in _compileResult.Errors)
                {
                    Debug.LogWarning($"TinyLang: the code doesn't compile ({Describe(d.Span.Line, header)}: {d.Message}); running the last version that did.", context);
                    break;
                }
            }
            return fallback;
        }

        public CompileResult LastCompileResult => _compileResult;
        public string SignatureError => _signatureError;

        // ---- Running ------------------------------------------------------------------------

        /// <summary>The run state of this field instance, kept for the Inspector. Recreated when the code changed.</summary>
        /// <summary>
        /// Hands a started coroutine run to the <see cref="TinyRunner"/>. Unless it is paused, it runs at
        /// once until its first wait. A runtime error is logged when the run ends.
        /// </summary>
        public void StartTicking(Execution run, Object owner)
        {
            TinyRunner.Register(run, owner, ended =>
            {
                if (ended.Status != ExecutionStatus.Failed || ended.Error == null) return;
                BuildSource(inputs, outputs, code, out int header);
                Debug.LogError($"TinyLang runtime error. {Describe(ended.Error.Span.Line, header)}: {ended.Error.Message}", owner);
            });
            if (!run.IsPaused) TinyRunner.TickRun(run, 0);
        }

        [NonSerialized] Execution _scratch;

        /// <summary>A second run state, not shown in the Inspector.</summary>
        protected Execution GetScratchExecution(CompiledScript script)
        {
            if (_scratch == null || _scratch.Program != script) _scratch = new Execution(script);
            FillUniRefs(_scratch);
            return _scratch;
        }

        public Execution GetExecution(CompiledScript script)
        {
            if (_execution == null || _executionScript != script)
            {
                // A run in progress follows the edited code (spec 5.3); anything else starts fresh.
                if (_execution != null && _execution.Status == ExecutionStatus.Running && _execution.Recompile(script))
                    _executionScript = script;
                else
                {
                    _execution?.Stop();
                    _execution = new Execution(script);
                    _executionScript = script;
                }
            }
            FillUniRefs(_execution);
            return _execution;
        }

        void FillUniRefs(Execution run)
        {
            run.UniRefs.Clear();
            if (uniRefs == null) return;
            foreach (TinyUniRef r in uniRefs)
                if (!string.IsNullOrEmpty(r.name) && r.value != null) run.UniRefs[r.name] = r.value;
        }

        /// <summary>Forgets the last run (the Inspector's ↺).</summary>
        public void ClearRun() => _execution?.Reset();

        /// <summary>The [In] values for an Inspector run: test objects for @UniRef rows, the row defaults otherwise.</summary>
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

        /// <summary>C# input values (unpacked from TIn) as interpreter values.</summary>
        protected static object[] ToRuntimeInputs(object[] host)
        {
            var values = new object[host.Length];
            for (int i = 0; i < host.Length; i++)
            {
                object v = host[i];
                if (v is Object o && o == null) v = null;
                values[i] = TinyLang.ToRuntime(v);
            }
            return values;
        }

        protected internal object PackOutputs(object[] runtime)
        {
            TupleShape shape = OutputShape;
            var host = new object[shape.Count];
            for (int i = 0; i < host.Length && i < runtime.Length; i++) host[i] = TinyLang.ToHost(runtime[i], shape.ElementTypes[i]);
            return shape.Pack(host);
        }

        internal void LogCompileProblem(Object context)
        {
            if (_signatureError != null)
            {
                Debug.LogError($"TinyLang: {_signatureError}", context);
                return;
            }
            if (_compileResult == null) return;
            BuildSource(inputs, outputs, code, out int header);
            foreach (Diagnostic d in _compileResult.Errors)
            {
                Debug.LogError($"TinyLang: the code doesn't compile. {Describe(d.Span.Line, header)}: {d.Message}", context);
                break;
            }
        }

        internal static string Describe(int sourceLine, int headerLines) =>
            sourceLine > headerLines ? "Line " + (sourceLine - headerLines) : "Signature row " + sourceLine;
    }
}
