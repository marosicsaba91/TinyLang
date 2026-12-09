using System;
using System.Collections.Generic;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    /// <summary>
    /// A successfully checked script, ready to run. Immutable and shared: every run keeps its own
    /// state in an <see cref="Execution"/>, so one compiled script can back many field instances.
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

        static VariableSymbol[] NoLocals => [];

        // Variables declared directly in each scope. They are reset to default(T) each time the
        // scope is entered (so loop bodies get fresh variables) and dropped when it is left.
        readonly Dictionary<Block, VariableSymbol[]> _blockLocals = new();
        readonly Dictionary<ForStatement, VariableSymbol[]> _forLocals = new();
        internal readonly VariableSymbol[] rootLocals;

        CompiledScript(CompileResult result, LanguageSchema language, ScriptKind kind, string source)
        {
            script = result.Script;
            this.source = source;
            variables = result.Variables;
            this.language = language;
            this.kind = kind;
            inputs = result.Inputs;
            outputs = result.Outputs;
            var inRows = new List<HeaderRow>();
            var outRows = new List<HeaderRow>();
            foreach (HeaderRow row in script.Header)
                if (row.Symbol != null) (row.IsOutput ? outRows : inRows).Add(row);
            inputRows = inRows;
            outputRows = outRows;
            rootLocals = CollectLocals(script.Statements);
        }

        /// <summary>
        /// Compiles and wraps a script. Returns null (and the diagnostics in <paramref name="result"/>)
        /// when it doesn't compile: code with errors never runs.
        /// </summary>
        public static CompiledScript Compile(string source, LanguageSchema language, CompileOptions options, out CompileResult result)
        {
            options = options ?? new CompileOptions();
            result = TinyCompiler.Compile(source, language, options);
            return result.Success ? new CompiledScript(result, language, options.Kind, source ?? "") : null;
        }

        public static CompiledScript Compile(string source, LanguageSchema language, CompileOptions options = null) =>
            Compile(source, language, options, out _);

        /// <summary>Wraps an existing compile result. Throws if it has errors (a programming mistake, not bad script input).</summary>
        public static CompiledScript FromResult(CompileResult result, LanguageSchema language, ScriptKind kind)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (!result.Success) throw new InvalidOperationException("A script with compile errors can't run");
            return new(result, language, kind, null);
        }

        internal VariableSymbol[] LocalsOf(Block block) =>
            block != null && _blockLocals.TryGetValue(block, out VariableSymbol[] v) ? v : NoLocals;

        internal VariableSymbol[] LocalsOf(ForStatement loop) =>
            _forLocals.TryGetValue(loop, out VariableSymbol[] v) ? v : NoLocals;

        VariableSymbol[] CollectLocals(List<Statement> statements)
        {
            var locals = new List<VariableSymbol>();
            foreach (Statement s in statements)
            {
                if (s is VariableDeclaration d && d.Symbol != null) locals.Add(d.Symbol);
                Visit(s);
            }
            return locals.Count == 0 ? NoLocals : [.. locals];
        }

        void VisitBlock(Block b)
        {
            if (b != null && !_blockLocals.ContainsKey(b)) _blockLocals.Add(b, CollectLocals(b.Statements));
        }

        void Visit(Statement s)
        {
            switch (s)
            {
                case IfStatement i:
                    foreach (IfBranch br in i.Branches) VisitBlock(br.Body);
                    VisitBlock(i.Else);
                    break;
                case WhileStatement w:
                    VisitBlock(w.Body);
                    break;
                case ForStatement f:
                    var forLocals = new List<VariableSymbol>();
                    if (f.Initializer is VariableDeclaration d && d.Symbol != null) forLocals.Add(d.Symbol);
                    if (f.KeySymbol != null) forLocals.Add(f.KeySymbol);
                    if (f.ValueSymbol != null) forLocals.Add(f.ValueSymbol);
                    _forLocals[f] = [.. forLocals];
                    VisitBlock(f.Body);
                    break;
                case VariableDeclaration vd when vd.Initializer is ForkExpression fd:
                    VisitBlock(fd.Body);
                    break;
                case Assignment a when a.Value is ForkExpression fa:
                    VisitBlock(fa.Body);
                    break;
                case ExpressionStatement e when e.Expression is ForkExpression fe:
                    VisitBlock(fe.Body);
                    break;
            }
        }
    }
}
