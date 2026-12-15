using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Tiny.Compiler;
using Tiny.Runtime;

namespace Tiny
{
    /// <summary>
    /// Where the values of a script's "link T name" lines come from: the platform injects them (in
    /// Unity, the objects picked in the Inspector). <see cref="TinyScript.Refs"/> is used without one.
    /// </summary>
    public interface IRefProvider
    {
        /// <summary>
        /// The C# value of the link line <paramref name="name"/> of <paramref name="type"/>: an object, or
        /// for a collection its items as any C# collection (a Map as an IDictionary, its keys may be text).
        /// False: none given (null).
        /// </summary>
        bool TryGetRef(string name, TinyType type, out object value);
    }

    /// <summary>
    /// The non-generic part of every script (<see cref="TinyMethod{TLang,TIn,TOut}"/>, <see cref="TinyObservable{TLang,TOut}"/>, <see cref="TinyEvent{TLang,TOut}"/>,
    /// <see cref="TinyCoroutine{TLang,TIn,TOut}"/>): the source, the C# signature, the cached compiled
    /// script, the link values, the breakpoints and the run state. There is one run at a time: the
    /// instance is its run. A new run stops the current one and starts from the top; the variables keep
    /// their values from one run to the next (only <see cref="Reset"/> or a "= value" resets them).
    /// 'await' the instance to wait until its run ends (finished, failed or stopped: check <see cref="Status"/>).
    /// </summary>
    public abstract class TinyScript
    {
        string _source = "";
        string _compiledSource;
        CompileResult _compileResult;
        CompiledScript _compiled;
        CompiledScript _executionScript;
        ICollection<int> _breakpoints = new HashSet<int>();

        public abstract Type LanguageType { get; }
        public abstract Type InputType { get; }
        public abstract Type OutputType { get; }
        public abstract ScriptKind Kind { get; }

        /// <summary>How many C# listeners an Observable or Event has (0 for the other kinds).</summary>
        public virtual int ListenerCount => 0;

        /// <summary>A TinyEvent that starts its main code over after each pass (false for the other kinds).</summary>
        public virtual bool IsBroadcasting => false;

        public TinyLang Language => TinyLang.Get(LanguageType);
        public TupleShape InputShape => TupleShape.Of(InputType);
        public TupleShape OutputShape => TupleShape.Of(OutputType);

        /// <summary>The whole script: the code, with its in / out rows among its lines.</summary>
        public string Source
        {
            get => _source;
            set => _source = value ?? "";
        }

        /// <summary>The values of the code's "link T name" lines, by name, as C# values, when there is no <see cref="RefProvider"/>. A missing one is null (none).</summary>
        public Dictionary<string, object> Refs { get; } = new();

        /// <summary>Supplies the link values instead of <see cref="Refs"/> (the platform's own storage).</summary>
        public IRefProvider RefProvider { get; set; }

        /// <summary>
        /// The breakpoint lines (1-based) a debug run (RunDebug) pauses at. A run reads this collection
        /// live, so a change applies to a run in progress. A normal run ignores them.
        /// </summary>
        public ICollection<int> Breakpoints
        {
            get => _breakpoints;
            set
            {
                _breakpoints = value;
                if (Execution != null) Execution.Breakpoints = value;
            }
        }

        /// <summary>The interpreter state of this instance (pointers, values), or null before the first run.</summary>
        public Execution Execution { get; private set; }
        public CompileResult LastCompileResult => _compileResult;
        public string SignatureError { get; private set; }

        // ---- Run state ----------------------------------------------------------------------

        public ExecutionStatus Status => Execution?.Status ?? ExecutionStatus.NotStarted;
        /// <summary>Started and not finished, including while waiting; false while paused.</summary>
        public bool IsRunning => Status == ExecutionStatus.Running && !Execution.IsPaused;
        public bool IsPaused => Status == ExecutionStatus.Running && Execution.IsPaused;
        public bool IsDone => Status == ExecutionStatus.Finished;
        public RuntimeError Error => Execution?.Error;

        /// <summary>0..1: what the main code set its 'prog' to; 1 once the run has finished.</summary>
        public float Progress => Execution?.Progress ?? 0;

        /// <summary>Raised after a tick (a step, a method run) that changed <see cref="Progress"/>, at most once per tick; with 1 when the run finishes.</summary>
        public event Action<float> ProgressChanged;

        public void Pause() => Execution?.Pause();

        /// <summary>Continues a paused run. A method runs on at once, to its end or the next breakpoint.</summary>
        public void Continue()
        {
            if (Execution == null) return;
            if (!Kind.RunsOverTime()) Execution.RunToEnd();
            else Execution.Continue();
        }

        /// <summary>Ends the run: no pointer any more. The values stay.</summary>
        public void Stop() => Execution?.Stop();

        /// <summary>Stops a run in progress, clears the pointers, and puts every variable back to default(T).</summary>
        public void Reset() => Execution?.Reset();

        /// <summary>
        /// The ticker the runs' ticking waits (Seconds, a polled 'wait until', C# coroutines) register with.
        /// Null: each run has its own, ticked by TinyCoroutine.Tick. Unity shares TinyRunner's.
        /// </summary>
        public TinyTicker Ticker { get; set; }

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
                if (InputShape.error != null) { error = "in: " + InputShape.error; return false; }
                if (OutputShape.error != null) { error = "out: " + OutputShape.error; return false; }
                inputTypes = Map(lang, InputShape, "in", ref error);
                outputTypes = Map(lang, OutputShape, "out", ref error);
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
                result[i] = lang.FindType(shape.elementTypes[i]);
                if (result[i] == null && error == null)
                    error = $"{side} type {shape.elementTypes[i].Name} is not registered in {lang.DisplayName}";
                else if (result[i] == TinyType.task && error == null)
                    error = $"{side} can't be a task";
            }
            return result;
        }

        public CompileOptions MakeOptions(TinyType[] ins, TinyType[] outs) =>
            new()
                { Kind = Kind, ExpectedInputs = ins, ExpectedOutputs = outs, ExpectedInputNames = _inputNames, ExpectedOutputNames = _outputNames };

        string[] _inputNames, _outputNames;

        /// <summary>The C# names of the signature's values (null where one has none), named in the signature errors. The platform knows them (a field's tuple names).</summary>
        public void SetSignatureNames(string[] inputs, string[] outputs)
        {
            if (SameNames(inputs, _inputNames) && SameNames(outputs, _outputNames)) return;
            _inputNames = inputs;
            _outputNames = outputs;
            _compileResult = null;
        }

        static bool SameNames(string[] a, string[] b) => a == null ? b == null : b != null && a.SequenceEqual(b);

        // ---- Compiling ----------------------------------------------------------------------

        /// <summary>
        /// Compiles the current source (cached until it changes). Returns null when the signature can't
        /// be used or the code has errors; see <see cref="LastCompileResult"/> and <see cref="SignatureError"/>.
        /// </summary>
        public CompiledScript GetCompiled()
        {
            if (!TryGetSignature(out TinyType[] ins, out TinyType[] outs, out string error))
            {
                SignatureError = error;
                _compiled = null;
                _compileResult = null;
                _compiledSource = null;
                return null;
            }
            SignatureError = null;
            if (_source == _compiledSource && _compileResult != null) return _compiled;
            _compiledSource = _source;
            _compiled = CompiledScript.Compile(_source, Language.Schema, MakeOptions(ins, outs), out _compileResult);
            return _compiled;
        }

        /// <summary>Why <see cref="GetCompiled"/> returned null, as one message, or null when it compiled.</summary>
        public string CompileProblem()
        {
            if (SignatureError != null) return "TinyLang: " + SignatureError;
            if (_compileResult == null) return null;
            foreach (Diagnostic d in _compileResult.Errors)
                return $"TinyLang: the code doesn't compile. Line {d.Span.Line}: {d.Message}";
            return null;
        }

        /// <summary>Why the run ended without finishing, as one message, or null.</summary>
        public string RuntimeProblem()
        {
            if (Execution == null || Execution.Status is ExecutionStatus.Finished or ExecutionStatus.Running) return null;
            if (Execution.Error == null) return "TinyLang: the run didn't finish";
            return $"TinyLang runtime error. Line {Execution.Error.span.Line}: {Execution.Error.message}";
        }

        // ---- Running ------------------------------------------------------------------------

        /// <summary>
        /// The interpreter state for <paramref name="script"/>, with the current link values and
        /// breakpoints. When the code changed, a run in progress follows the edited code (spec 5.3) and
        /// the values are carried over.
        /// </summary>
        public Execution GetExecution(CompiledScript script)
        {
            if (Execution == null || _executionScript != script)
            {
                if (Execution != null && Execution.Recompile(script))
                    _executionScript = script;
                else
                {
                    Execution?.Stop();
                    Execution = new(script);
                    Execution.ProgressChanged += p => ProgressChanged?.Invoke(p);
                    _executionScript = script;
                    Created(Execution);
                }
            }
            FillRefs(Execution);
            Execution.Breakpoints = _breakpoints;
            if (Ticker != null) Execution.Ticker = Ticker;
            return Execution;
        }

        /// <summary>A new interpreter state was made for this instance (the first run, or code that can't follow a run): hook it up.</summary>
        protected virtual void Created(Execution run) { }

        /// <summary>The compiled script's interpreter state. A compile error stops the current run and throws an <see cref="InvalidOperationException"/>.</summary>
        protected Execution Prepare()
        {
            CompiledScript script = GetCompiled();
            if (script != null) return GetExecution(script);
            Stop();
            throw new InvalidOperationException(CompileProblem());
        }

        void FillRefs(Execution run)
        {
            run.refs.Clear();
            TinyLang lang = Language;
            foreach (VariableSymbol v in run.Program.variables)
            {
                if (!v.isRef || v.kind != VariableKind.Local) continue;
                object host;
                bool given = RefProvider != null ? RefProvider.TryGetRef(v.name, v.type, out host) : Refs.TryGetValue(v.name, out host);
                if (given) run.refs[v.name] = RefValue(lang, v.type, host);
            }
        }

        /// <summary>
        /// A link value from its C# value: an object as it is, a collection of the declared type as it
        /// is (shared), any other C# collection copied into a new one of that type (an item that doesn't
        /// fit is none, a Map's text key is parsed).
        /// </summary>
        public static object RefValue(TinyLang lang, TinyType type, object host)
        {
            object value = lang.ToRuntime(host);
            if (!type.IsCollection || value == null || RuntimeValues.Fits(value, type, out _)) return value;
            object made = Collections.Create(type);
            if (value is IDictionary map)
            {
                IDictionary target = (IDictionary)made;
                foreach (DictionaryEntry e in map)
                {
                    object key = e.Key is string text && type.KeyType.kind != TypeKind.String ? Collections.KeyFromText(type.KeyType, text) : e.Key;
                    target[key] = Item(lang, type.ElementType, e.Value);
                }
                return made;
            }
            foreach (object item in (IEnumerable)value)
            {
                if (made is IList list) list.Add(Item(lang, type.ElementType, item));
                else Collections.AddToSet(made, Item(lang, type.ElementType, item));
            }
            return made;
        }

        static object Item(TinyLang lang, TinyType type, object host) =>
            RuntimeValues.Fits(lang.ToRuntime(host), type, out object fitted) ? fitted : null;

        /// <summary>C# input values (unpacked from TIn) as interpreter values.</summary>
        protected object[] ToRuntimeInputs(object input)
        {
            TinyLang lang = Language;
            object[] host = InputShape.Unpack(input);
            object[] values = new object[host.Length];
            for (int i = 0; i < host.Length; i++) values[i] = lang.ToRuntime(host[i]);
            return values;
        }

        /// <summary>Interpreter output values, packed into a TOut.</summary>
        protected object PackOutputs(object[] runtime)
        {
            TinyLang lang = Language;
            TupleShape shape = OutputShape;
            object[] host = new object[shape.Count];
            for (int i = 0; i < host.Length && i < runtime.Length; i++) host[i] = lang.ToHost(runtime[i], shape.elementTypes[i]);
            return shape.Pack(host);
        }
    }

    /// <summary>The typed part shared by <see cref="TinyMethod{TLang,TIn,TOut}"/> and <see cref="TinyCoroutine{TLang,TIn,TOut}"/>.</summary>
    public abstract class TinyScript<TLang, TIn, TOut> : TinyScript where TLang : TinyLang, new()
    {
        public override Type LanguageType => typeof(TLang);
        public override Type InputType => typeof(TIn);
        public override Type OutputType => typeof(TOut);

        /// <summary>The outputs of the finished run. Reading them before the run is done throws (with the runtime error, if any).</summary>
        public TOut Result
        {
            get
            {
                if (!IsDone) throw new InvalidOperationException(RuntimeProblem() ?? "The TinyLang run is not done");
                return (TOut)PackOutputs(Execution.GetOutputs());
            }
        }

        Action<TOut> _onEnd;

        /// <summary>The next run's onEnd: called with the outputs if that run finishes (not when it stops, fails or resets), then dropped.</summary>
        protected void OnEnd(Execution run, Action<TOut> onEnd)
        {
            run.Ended -= RunEnded;
            run.Ended += RunEnded;
            _onEnd = onEnd;
        }

        void RunEnded(Execution run)
        {
            Action<TOut> onEnd = _onEnd;
            _onEnd = null;
            if (onEnd != null && run.Status == ExecutionStatus.Finished) onEnd((TOut)PackOutputs(run.GetOutputs()));
        }
    }
}
