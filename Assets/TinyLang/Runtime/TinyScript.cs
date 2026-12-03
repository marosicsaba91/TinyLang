using System;
using Tiny.Compiler;
using Tiny.Runtime;

namespace Tiny
{
    /// <summary>
    /// The non-generic part shared by every typed script (<see cref="TinyMethod{TLang,TIn,TOut}"/>,
    /// <see cref="TinyCoroutine{TLang,TIn,TOut}"/> and the Unity fields): the C# signature, the cached
    /// compiled script, the last run, and the value conversion at the boundary. A subclass says where
    /// the source comes from (<see cref="BuildSource"/>) and where @Ref values come from
    /// (<see cref="FillRefs"/>).
    /// </summary>
    [Serializable]
    public abstract class TinyScript
    {
        string _compiledSource;
        CompileResult _compileResult;
        CompiledScript _compiled;
        string _signatureError;
        Execution _execution;
        CompiledScript _executionScript;

        public abstract Type LanguageType { get; }
        public abstract Type InputType { get; }
        public abstract Type OutputType { get; }
        public abstract ScriptKind Kind { get; }

        public TinyLang Language => TinyLang.Get(LanguageType);
        public TupleShape InputShape => TupleShape.Of(InputType);
        public TupleShape OutputShape => TupleShape.Of(OutputType);

        /// <summary>The last run, or null.</summary>
        public Execution LastRun => _execution;

        public CompileResult LastCompileResult => _compileResult;
        public string SignatureError => _signatureError;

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
            TinyType[] result = new TinyType[shape.Count];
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

        public CompileOptions MakeOptions(TinyType[] ins, TinyType[] outs) =>
            new CompileOptions { Kind = Kind, ExpectedInputs = ins, ExpectedOutputs = outs };

        // ---- Source and compiling -----------------------------------------------------------

        /// <summary>The text that is compiled: the [In] / [Out] rows, then the code. <paramref name="headerLines"/> is how many lines come before the code.</summary>
        public abstract string BuildSource(out int headerLines);

        /// <summary>Called with the signature's types right before compiling (the Unity field syncs its rows here).</summary>
        protected virtual void BeforeCompile(TinyType[] inputTypes, TinyType[] outputTypes) { }

        /// <summary>
        /// Compiles the current source (cached until it changes). Returns null when the signature can't
        /// be used or the code has errors; see <see cref="LastCompileResult"/> and <see cref="SignatureError"/>.
        /// </summary>
        public CompiledScript GetCompiled()
        {
            if (!TryGetSignature(out TinyType[] ins, out TinyType[] outs, out string error))
            {
                _signatureError = error;
                _compiled = null;
                _compileResult = null;
                _compiledSource = null;
                return null;
            }
            _signatureError = null;
            BeforeCompile(ins, outs);
            string source = BuildSource(out _);
            if (source == _compiledSource && _compileResult != null) return _compiled;
            _compiledSource = source;
            _compiled = CompiledScript.Compile(source, Language.Schema, MakeOptions(ins, outs), out _compileResult);
            return _compiled;
        }

        /// <summary>Why <see cref="GetCompiled"/> returned null, as one message, or null when it compiled.</summary>
        public string CompileProblem()
        {
            if (_signatureError != null) return "TinyLang: " + _signatureError;
            if (_compileResult == null) return null;
            BuildSource(out int header);
            foreach (Diagnostic d in _compileResult.Errors)
                return $"TinyLang: the code doesn't compile. {Describe(d.Span.Line, header)}: {d.Message}";
            return null;
        }

        /// <summary>A runtime error of the last run as one message, or null.</summary>
        public string RuntimeProblem(Execution run)
        {
            if (run == null || run.Status == ExecutionStatus.Finished) return null;
            if (run.Error == null) return "TinyLang: the run didn't finish";
            BuildSource(out int header);
            return $"TinyLang runtime error. {Describe(run.Error.Span.Line, header)}: {run.Error.Message}";
        }

        /// <summary>"Line N" of the code, or "Signature row N" for a line of the generated header.</summary>
        public static string Describe(int sourceLine, int headerLines) =>
            sourceLine > headerLines ? "Line " + (sourceLine - headerLines) : "Signature row " + sourceLine;

        // ---- Running ------------------------------------------------------------------------

        /// <summary>
        /// The run state of this script instance, reused between calls. When the code changed, a run in
        /// progress follows the edited code (spec 5.3); anything else starts fresh.
        /// </summary>
        public Execution GetExecution(CompiledScript script)
        {
            if (_execution == null || _executionScript != script)
            {
                if (_execution != null && _execution.Status == ExecutionStatus.Running && _execution.Recompile(script))
                    _executionScript = script;
                else
                {
                    _execution?.Stop();
                    _execution = new Execution(script);
                    _executionScript = script;
                }
            }
            _execution.Refs.Clear();
            FillRefs(_execution);
            return _execution;
        }

        /// <summary>Puts the values of the code's "T name = @Ref" lines into <see cref="Execution.Refs"/>, by name.</summary>
        protected abstract void FillRefs(Execution run);

        /// <summary>Forgets the last run.</summary>
        public void ClearRun() => _execution?.Reset();

        /// <summary>C# input values (unpacked from TIn) as interpreter values.</summary>
        protected object[] ToRuntimeInputs(object[] host)
        {
            TinyLang lang = Language;
            object[] values = new object[host.Length];
            for (int i = 0; i < host.Length; i++) values[i] = lang.ToRuntime(host[i]);
            return values;
        }

        /// <summary>Interpreter output values, packed into a TOut.</summary>
        public object PackOutputs(object[] runtime)
        {
            TinyLang lang = Language;
            TupleShape shape = OutputShape;
            object[] host = new object[shape.Count];
            for (int i = 0; i < host.Length && i < runtime.Length; i++) host[i] = lang.ToHost(runtime[i], shape.ElementTypes[i]);
            return shape.Pack(host);
        }

        /// <summary>Starts a coroutine run (it stays before its first statement until ticked).</summary>
        protected Execution StartRun(object input)
        {
            CompiledScript script = GetCompiled();
            if (script == null) return null;
            Execution run = GetExecution(script);
            run.Start(ToRuntimeInputs(InputShape.Unpack(input)));
            return run;
        }
    }
}
