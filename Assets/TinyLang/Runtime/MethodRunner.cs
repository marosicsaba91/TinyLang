using System;
using System.Collections.Generic;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    public sealed class MethodResult
    {
        public ExecutionStatus status;
        /// <summary>The [Out] values by position. On failure: their values at the moment of the error.</summary>
        public object[] outputs;
        public RuntimeError error;
        public int steps;

        public bool Succeeded => status == ExecutionStatus.Finished;
    }

    /// <summary>Runs a TinyMethod to completion in one call.</summary>
    public static class MethodRunner
    {
        /// <summary>Runs on a fresh <see cref="Execution"/>.</summary>
        public static MethodResult Run(CompiledScript script, IReadOnlyList<object> inputs = null, ExecutionOptions options = null) =>
            Run(new(script, options), inputs);

        /// <summary>Runs <paramref name="execution"/> from the top to the end. Its variables keep their values (see <see cref="Execution.Start"/>).</summary>
        public static MethodResult Run(Execution execution, IReadOnlyList<object> inputs = null)
        {
            execution.Start(inputs);
            execution.RunToEnd();
            return new()
            {
                status = execution.Status,
                outputs = execution.GetOutputs(),
                error = execution.Error,
                steps = execution.StepCount,
            };
        }

        /// <summary>
        /// Compiles <paramref name="code"/> as a method and runs it once, with its variables passed by
        /// name. Every [In] row and every "[Ref] T name" line reads the entry of its name: a
        /// missing entry or a value of the wrong type throws an <see cref="ArgumentException"/>, keys
        /// the script doesn't use are ignored. When the run finishes, each [Out] row's value is written
        /// into <paramref name="variables"/> under its name. Compile and runtime errors throw an
        /// <see cref="InvalidOperationException"/>.
        ///
        /// The convenience path (tests, tools). It compiles on every call: code that runs often should
        /// keep a <see cref="CompiledScript"/>, or a TinyMethod field.
        /// </summary>
        public static void Run(LanguageSchema language, string code, Dictionary<string, object> variables, ExecutionOptions options = null)
        {
            if (language == null) throw new ArgumentNullException(nameof(language));
            if (variables == null) throw new ArgumentNullException(nameof(variables));

            var compileOptions = new CompileOptions { Kind = ScriptKind.Method, WarnUnusedVariables = false };
            CompiledScript script = CompiledScript.Compile(code, language, compileOptions, out CompileResult compiled);
            if (script == null)
                throw new InvalidOperationException("TinyLang compile error:\n" + string.Join("\n", compiled.Errors));

            var execution = new Execution(script, options);
            var inputs = new object[script.inputs.Count];
            for (int i = 0; i < inputs.Length; i++) inputs[i] = Take(variables, script.inputs[i]);
            foreach (VariableSymbol v in script.variables)
                if (v.IsRef && v.Kind == VariableKind.Local) execution.refs[v.Name] = Take(variables, v);

            MethodResult result = Run(execution, inputs);
            if (!result.Succeeded)
                throw new InvalidOperationException(result.error == null ? "TinyLang: the run didn't finish" : "TinyLang " + result.error);
            for (int i = 0; i < script.outputs.Count; i++) variables[script.outputs[i].Name] = result.outputs[i];
        }

        static object Take(Dictionary<string, object> variables, VariableSymbol v)
        {
            if (!variables.TryGetValue(v.Name, out object value))
                throw new ArgumentException($"Missing variable '{v.Name}' ({v.Type.Name})");
            if (!RuntimeValues.Fits(value, v.Type, out object converted))
                throw new ArgumentException($"'{v.Name}' expects {v.Type.Name}, got {(value == null ? "null" : value.GetType().Name)}");
            return converted;
        }
    }
}
