using System;
using System.Collections.Generic;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    /// <summary>
    /// A successfully checked script, compiled to closures and ready to run. Immutable and shared: every run keeps
    /// its own state in an <see cref="Execution"/>, so one compiled script can back many field instances.
    /// </summary>
    public sealed class CompiledScript
    {
        public readonly Script script;
        public readonly LanguageSchema language;
        public readonly ScriptKind kind;
        public readonly IReadOnlyList<VariableSymbol> inputs;
        public readonly IReadOnlyList<VariableSymbol> outputs;
        public readonly IReadOnlyList<HeaderRow> inputRows;
        public readonly IReadOnlyList<HeaderRow> outputRows;
        /// <summary>The compiled text (header rows and code), or null when unknown. Needed to remap a paused run onto edited code.</summary>
        public readonly string source;
        /// <summary>Every variable, header rows included, in declaration order.</summary>
        public readonly IReadOnlyList<VariableSymbol> variables;

        // Every variable has a fixed slot in the runs' value stores.
        readonly Dictionary<VariableSymbol, int> _slots = new();
        readonly List<VariableSymbol> _slotSymbols = [];
        internal readonly VariableSymbol[] slotSymbols;
        /// <summary>The slots of the code's own variables (not the rows).</summary>
        internal readonly int[] localSlots;
        /// <summary>The slots of the block variables (scope depth above 0): what a fork copies.</summary>
        internal readonly int[] blockSlots;
        internal readonly int[] rowSlots;
        internal readonly HeaderRow[] rows;

        internal BlockCode root;
        internal readonly Dictionary<Block, BlockCode> blocks = new();
        internal readonly Dictionary<Statement, StatementCode> statements = new();
        internal readonly Dictionary<ForkExpression, ForkCode> forks = new();
        internal readonly Dictionary<HeaderRow, Func<Execution, object>> rowDefaults = new();
        internal int frameCount, waitCount, forkCount;

        CompiledScript(CompileResult result, LanguageSchema language, ScriptKind kind, string source)
        {
            script = result.Script;
            this.source = source;
            variables = result.Variables;
            this.language = language;
            this.kind = kind;
            inputs = result.Inputs;
            outputs = result.Outputs;
            List<HeaderRow> inRows = [], outRows = [], all = [];
            foreach (HeaderRow row in script.header)
            {
                if (row.symbol == null) continue;
                (row.isOutput ? outRows : inRows).Add(row);
                all.Add(row);
            }
            if (script.result != null)
            {
                outRows.Add(script.result);
                all.Add(script.result);
            }
            inputRows = inRows;
            outputRows = outRows;
            rows = [.. all];

            foreach (VariableSymbol v in variables) SlotOf(v);
            new ScriptCompiler(this).Compile();
            slotSymbols = [.. _slotSymbols];
            rowSlots = new int[rows.Length];
            for (int i = 0; i < rows.Length; i++) rowSlots[i] = _slots[rows[i].symbol];
            List<int> locals = [], deep = [];
            for (int s = 0; s < slotSymbols.Length; s++)
            {
                if (slotSymbols[s].kind == VariableKind.Local) locals.Add(s);
                if (slotSymbols[s].scopeDepth > 0) deep.Add(s);
            }
            localSlots = [.. locals];
            blockSlots = [.. deep];
        }

        internal int SlotCount => slotSymbols.Length;

        /// <summary>A variable's slot (given one while compiling), or -1 for a variable of other code.</summary>
        internal int SlotOf(VariableSymbol v)
        {
            if (_slots.TryGetValue(v, out int s)) return s;
            if (slotSymbols != null) return -1;
            s = _slotSymbols.Count;
            _slots.Add(v, s);
            _slotSymbols.Add(v);
            return s;
        }

        /// <summary>
        /// Compiles and wraps a script. Returns null (and the diagnostics in <paramref name="result"/>)
        /// when it doesn't compile: code with errors never runs.
        /// </summary>
        public static CompiledScript Compile(string source, LanguageSchema language, CompileOptions options, out CompileResult result)
        {
            options = options ?? new CompileOptions();
            result = TinyCompiler.Compile(source, language, options);
            return result.Success ? new CompiledScript(result, language, options.kind, source ?? "") : null;
        }

        public static CompiledScript Compile(string source, LanguageSchema language, CompileOptions options = null) =>
            Compile(source, language, options, out _);

        /// <summary>Wraps an existing compile result. Throws if it has errors (a programming mistake, not bad script input).</summary>
        public static CompiledScript FromResult(CompileResult result, LanguageSchema language, ScriptKind kind)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (!result.Success) throw new InvalidOperationException("A script with compile errors can't run");
            return new CompiledScript(result, language, kind, null);
        }

        internal StatementCode CodeOf(Statement s) => statements.GetValueOrDefault(s);
    }
}
