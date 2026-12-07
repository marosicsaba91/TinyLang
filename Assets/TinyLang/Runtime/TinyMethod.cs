using System;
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
    /// In Unity, use the serialized TinyUnityMethod field.
    /// </summary>
    public class TinyMethod<TLang, TIn, TOut> : TinyScript<TLang, TIn, TOut> where TLang : TinyLang, new()
    {
        public TinyMethod() { }

        public TinyMethod(string source)
        {
            Source = source;
        }

        public override ScriptKind Kind => ScriptKind.Method;

        /// <summary>
        /// Runs the script from the top with real arguments and returns its outputs. Breakpoints are
        /// ignored. The variables keep their values from the last run (only a "= value" in the code
        /// resets one; see <see cref="ResetAndRun"/>). A compile error or a runtime error throws an
        /// <see cref="InvalidOperationException"/>.
        /// </summary>
        public TOut Run(TIn input)
        {
            Execution run = Prepare();
            run.Start(ToRuntimeInputs(input));
            run.RunToEnd();
            if (run.Status != ExecutionStatus.Finished) throw new InvalidOperationException(RuntimeProblem());
            return (TOut)PackOutputs(run.GetOutputs());
        }

        /// <summary><see cref="TinyScript.Reset"/> (every variable back to default), then <see cref="Run"/>.</summary>
        public TOut ResetAndRun(TIn input)
        {
            Reset();
            return Run(input);
        }

        /// <summary>
        /// Like <see cref="Run"/>, in debug mode: the run pauses at each breakpoint it reaches, until
        /// <see cref="TinyScript.Continue"/> runs it on. When the run has a pointer (paused, or set by
        /// hand), it plays on from there with these inputs instead of starting from the top. Without a
        /// breakpoint hit it is done at once. Read <see cref="TinyScript{TLang,TIn,TOut}.Result"/> when
        /// it is done; yield it from a C# coroutine to wait. A compile error throws an <see cref="InvalidOperationException"/>.
        /// </summary>
        public TinyMethod<TLang, TIn, TOut> RunDebug(TIn input)
        {
            Execution run = Prepare();
            run.Resume(ToRuntimeInputs(input), true);
            run.RunToEnd();
            return this;
        }
    }

    /// <summary>
    /// A typed script that runs over time, usable from any C# host: it may wait (WaitSeconds,
    /// WaitFrame, WaitUntil, blocking C# coroutines) and can be paused, stepped and stopped. The host
    /// drives it with <see cref="Tick"/>. The source holds the [In] / [Out] rows and the code. In Unity,
    /// use the serialized TinyUnityCoroutine field, which the shared runner ticks every frame.
    /// </summary>
    public class TinyCoroutine<TLang, TIn, TOut> : TinyScript<TLang, TIn, TOut> where TLang : TinyLang, new()
    {
        public TinyCoroutine() { }

        public TinyCoroutine(string source)
        {
            Source = source;
        }

        public override ScriptKind Kind => ScriptKind.Coroutine;

        /// <summary>
        /// Starts the script from the beginning (a run in progress stops; there is no queue) and runs it
        /// up to its first wait. Breakpoints are ignored. The variables keep their values from the last
        /// run (see <see cref="ResetAndRun"/>). Returns this instance: yield it from a C# coroutine to
        /// wait for the end. A compile error throws an <see cref="InvalidOperationException"/>.
        /// </summary>
        public TinyCoroutine<TLang, TIn, TOut> Run(TIn input)
        {
            Execution run = Prepare();
            run.Start(ToRuntimeInputs(input));
            run.Tick(0);
            return this;
        }

        /// <summary><see cref="TinyScript.Reset"/> (every variable back to default), then <see cref="Run"/>.</summary>
        public TinyCoroutine<TLang, TIn, TOut> ResetAndRun(TIn input)
        {
            Reset();
            return Run(input);
        }

        /// <summary>
        /// Like <see cref="Run"/>, in debug mode: the run pauses at each breakpoint it reaches, until it is
        /// continued. When the run has a pointer (paused, or set by hand), it plays on from there with
        /// these inputs instead of starting from the top.
        /// </summary>
        public TinyCoroutine<TLang, TIn, TOut> RunDebug(TIn input)
        {
            Execution run = Prepare();
            run.Resume(ToRuntimeInputs(input), true);
            run.Tick(0);
            return this;
        }

        /// <summary>Advances the run by <paramref name="deltaTime"/> seconds. Returns its status.</summary>
        public ExecutionStatus Tick(float deltaTime) => Execution?.Tick(deltaTime) ?? ExecutionStatus.NotStarted;
    }
}
