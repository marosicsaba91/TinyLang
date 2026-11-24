using System;
using System.Collections.Generic;

namespace Tiny.Compiler
{
    public sealed class CompileResult
    {
        /// <summary>The checked syntax tree. Always set, even when there are errors.</summary>
        public Script Script { get; internal set; }
        /// <summary>Errors and warnings, sorted by position.</summary>
        public IReadOnlyList<Diagnostic> Diagnostics { get; internal set; }
        /// <summary>True when there are no errors. Warnings don't stop the code from running.</summary>
        public bool Success { get; internal set; }

        /// <summary>The [In] rows, by position.</summary>
        public IReadOnlyList<VariableSymbol> Inputs { get; internal set; }
        /// <summary>The [Out] rows, by position.</summary>
        public IReadOnlyList<VariableSymbol> Outputs { get; internal set; }
        /// <summary>Code variables declared "T name = @UniRef", in source order.</summary>
        public IReadOnlyList<VariableSymbol> UniRefs { get; internal set; }
        /// <summary>Every variable, header rows included, in declaration order.</summary>
        public IReadOnlyList<VariableSymbol> Variables { get; internal set; }

        public IEnumerable<Diagnostic> Errors
        {
            get { foreach (Diagnostic d in Diagnostics) if (d.IsError) yield return d; }
        }

        public IEnumerable<Diagnostic> Warnings
        {
            get { foreach (Diagnostic d in Diagnostics) if (!d.IsError) yield return d; }
        }
    }

    /// <summary>Lexes, parses and type-checks a script. Never throws on any input text.</summary>
    public static class TinyCompiler
    {
        public static CompileResult Compile(string source, LanguageSchema schema, CompileOptions options = null)
        {
            if (schema == null) throw new ArgumentNullException(nameof(schema));
            var diagnostics = new DiagnosticBag();
            var result = new CompileResult
            {
                Inputs = Array.Empty<VariableSymbol>(),
                Outputs = Array.Empty<VariableSymbol>(),
                UniRefs = Array.Empty<VariableSymbol>(),
                Variables = Array.Empty<VariableSymbol>(),
            };
            try
            {
                Script script = Parser.Parse(source ?? "", diagnostics);
                result.Script = script;
                var checker = new TypeChecker(schema, options, diagnostics);
                checker.Check(script);
                result.Inputs = checker.Inputs;
                result.Outputs = checker.Outputs;
                result.UniRefs = checker.UniRefs;
                result.Variables = checker.Variables;
            }
            catch (Exception e)
            {
                // A bug in the compiler must never take the editor down with it.
                diagnostics.Error(new TextSpan(0, 0, 1, 1), "Internal compiler error: " + e.GetType().Name + ": " + e.Message);
            }
            if (result.Script == null) result.Script = new Script();
            result.Diagnostics = diagnostics.ToSortedList();
            result.Success = !diagnostics.HasErrors;
            return result;
        }
    }
}
