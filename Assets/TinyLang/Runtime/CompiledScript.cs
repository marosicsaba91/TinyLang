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
        public readonly Script Script;
        public readonly LanguageSchema Language;
        public readonly ScriptKind Kind;
        public readonly IReadOnlyList<VariableSymbol> Inputs;
        public readonly IReadOnlyList<VariableSymbol> Outputs;
        public readonly IReadOnlyList<HeaderRow> InputRows;
        public readonly IReadOnlyList<HeaderRow> OutputRows;
        /// <summary>The compiled text (header rows and code), or null when unknown. Needed to remap a paused run onto edited code.</summary>
        public readonly string Source;
        /// <summary>Every variable, header rows included, in declaration order.</summary>
        public readonly IReadOnlyList<VariableSymbol> Variables;

        static readonly VariableSymbol[] NoLocals = new VariableSymbol[0];

        // Variables declared directly in each scope. They are reset to default(T) each time the
        // scope is entered (so loop bodies get fresh variables) and dropped when it is left.
        readonly Dictionary<Block, VariableSymbol[]> _blockLocals = new Dictionary<Block, VariableSymbol[]>();
        readonly Dictionary<ForStatement, VariableSymbol[]> _forLocals = new Dictionary<ForStatement, VariableSymbol[]>();
        internal readonly VariableSymbol[] RootLocals;

        CompiledScript(CompileResult result, LanguageSchema language, ScriptKind kind, string source)
        {
            Script = result.Script;
            Source = source;
            Variables = result.Variables;
            Language = language;
            Kind = kind;
            Inputs = result.Inputs;
            Outputs = result.Outputs;
            var inRows = new List<HeaderRow>();
            var outRows = new List<HeaderRow>();
            foreach (HeaderRow row in Script.Header)
                if (row.Symbol != null) (row.IsOutput ? outRows : inRows).Add(row);
            InputRows = inRows;
            OutputRows = outRows;
            RootLocals = CollectLocals(Script.Statements);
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
            return new CompiledScript(result, language, kind, null);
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
            return locals.Count == 0 ? NoLocals : locals.ToArray();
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
                    _forLocals[f] = forLocals.ToArray();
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
