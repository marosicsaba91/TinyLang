using System;
using System.Collections.Generic;
using Tiny.Compiler;
using Tiny.Runtime;

namespace Tiny
{
    /// <summary>
    /// A typed script that runs to completion in one call, usable from any C# host. Waits and fork are
    /// compile errors. TIn / TOut: a tuple for several values, the plain type for one value,
    /// System.ValueTuple (alias it as None) for nothing. The source holds the [In] / [Out] rows
    /// (matched to TIn / TOut by position) and the code:
    /// <code>
    /// TinyMethod&lt;TinyLang, (int a, int b), int&gt; add = new TinyMethod&lt;TinyLang, (int a, int b), int&gt;(
    ///     "[In] int a = 0\n[In] int b = 0\n[Out] int result = 0\nresult = a + b");
    /// int sum = add.Run((2, 3));
    /// </code>
    /// In Unity, use the serialized UniMethod field instead.
    /// </summary>
    public class TinyMethod<TLang, TIn, TOut> : TinyScript where TLang : TinyLang, new()
    {
        string _source = "";

        public TinyMethod() { }

        public TinyMethod(string source)
        {
            Source = source;
        }

        /// <summary>The whole script: the code, with its [In] / [Out] rows among its lines.</summary>
        public string Source
        {
            get => _source;
            set => _source = value ?? "";
        }

        /// <summary>The values of the code's "T name = @Ref" lines, by name, as C# values. A missing one is null (none).</summary>
        public Dictionary<string, object> Refs { get; } = new Dictionary<string, object>();

        public override Type LanguageType => typeof(TLang);
        public override Type InputType => typeof(TIn);
        public override Type OutputType => typeof(TOut);
        public override ScriptKind Kind => ScriptKind.Method;

        public override string BuildSource() => _source;

        protected override void FillRefs(Execution run)
        {
            TinyLang lang = Language;
            foreach (KeyValuePair<string, object> pair in Refs) run.Refs[pair.Key] = lang.ToRuntime(pair.Value);
        }

        /// <summary>
        /// Runs the script from the top with real arguments and returns its outputs. The variables keep
        /// their values from the last run (only a "= value" in the code resets one; see
        /// <see cref="ResetAndRun"/>). A compile error or a runtime error throws an
        /// <see cref="InvalidOperationException"/>.
        /// </summary>
        public TOut Run(TIn input)
        {
            CompiledScript script = GetCompiled();
            if (script == null) throw new InvalidOperationException(CompileProblem());
            Execution run = GetExecution(script);
            MethodRunner.Run(run, ToRuntimeInputs(InputShape.Unpack(input)));
            if (run.Status != ExecutionStatus.Finished) throw new InvalidOperationException(RuntimeProblem(run));
            return (TOut)PackOutputs(run.GetOutputs());
        }

        /// <summary><see cref="TinyScript.Reset"/> (every variable back to default), then <see cref="Run"/>.</summary>
        public TOut ResetAndRun(TIn input)
        {
            Reset();
            return Run(input);
        }
    }

    /// <summary>
    /// A typed script that runs over time, usable from any C# host: it may wait (WaitSeconds,
    /// WaitFrame, WaitUntil, blocking C# coroutines) and can be paused, stepped and stopped. The host
    /// drives it with <see cref="Tick"/>. The source holds the [In] / [Out] rows and the code. In Unity,
    /// use the serialized UniCoroutine field, which the shared runner ticks every frame.
    /// </summary>
    public class TinyCoroutine<TLang, TIn, TOut> : TinyScript where TLang : TinyLang, new()
    {
        string _source = "";

        public TinyCoroutine() { }

        public TinyCoroutine(string source)
        {
            Source = source;
        }

        /// <summary>The whole script: the code, with its [In] / [Out] rows among its lines.</summary>
        public string Source
        {
            get => _source;
            set => _source = value ?? "";
        }

        /// <summary>The values of the code's "T name = @Ref" lines, by name, as C# values. A missing one is null (none).</summary>
        public Dictionary<string, object> Refs { get; } = new Dictionary<string, object>();

        public override Type LanguageType => typeof(TLang);
        public override Type InputType => typeof(TIn);
        public override Type OutputType => typeof(TOut);
        public override ScriptKind Kind => ScriptKind.Coroutine;

        public override string BuildSource() => _source;

        protected override void FillRefs(Execution run)
        {
            TinyLang lang = Language;
            foreach (KeyValuePair<string, object> pair in Refs) run.Refs[pair.Key] = lang.ToRuntime(pair.Value);
        }

        /// <summary>
        /// Starts the script from the beginning (a run in progress restarts) and runs it up to its first
        /// wait. The variables keep their values from the last run (see <see cref="ResetAndStart"/>). A
        /// compile error throws an <see cref="InvalidOperationException"/>.
        /// </summary>
        public void Start(TIn input)
        {
            Execution run = StartRun(input);
            if (run == null) throw new InvalidOperationException(CompileProblem());
            run.Tick(0);
        }

        /// <summary><see cref="TinyScript.Reset"/> (every variable back to default), then <see cref="Start"/>.</summary>
        public void ResetAndStart(TIn input)
        {
            Reset();
            Start(input);
        }

        /// <summary>Advances the run by <paramref name="deltaTime"/> seconds. Returns its status.</summary>
        public ExecutionStatus Tick(float deltaTime) => LastRun == null ? ExecutionStatus.NotStarted : LastRun.Tick(deltaTime);

        public ExecutionStatus Status => LastRun?.Status ?? ExecutionStatus.NotStarted;
        public bool IsRunning => Status == ExecutionStatus.Running && !LastRun.IsPaused;
        public bool IsPaused => Status == ExecutionStatus.Running && LastRun.IsPaused;
        public bool IsDone => Status == ExecutionStatus.Finished;
        public void Pause() => LastRun?.Pause();
        public void Continue() => LastRun?.Continue();
        public void Stop() => LastRun?.Stop();

        /// <summary>The outputs of a finished run. Reading them before the run is done throws (with the runtime error, if any).</summary>
        public TOut Result
        {
            get
            {
                if (!IsDone) throw new InvalidOperationException(RuntimeProblem(LastRun) ?? "The TinyCoroutine run is not done");
                return (TOut)PackOutputs(LastRun.GetOutputs());
            }
        }
    }
}
