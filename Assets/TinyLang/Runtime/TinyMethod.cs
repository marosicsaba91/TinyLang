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
        /// breakpoint hit it is done at once. <paramref name="onEnd"/> gets the outputs when it finishes.
        /// A compile error throws an <see cref="InvalidOperationException"/>.
        /// </summary>
        public void RunDebug(TIn input, Action<TOut> onEnd = null)
        {
            Execution run = Prepare();
            OnEnd(run, onEnd);
            run.Resume(ToRuntimeInputs(input), true);
            run.RunToEnd();
        }
    }

    /// <summary>
    /// A typed script that runs over time, usable from any C# host: it may wait ('wait Seconds(1)',
    /// 'wait until c', 'wait UntilChange(x)', C# coroutines and host callbacks) and can be paused, stepped and
    /// stopped. It runs synchronously until it waits; each wait resumes it itself, at once (an event)
    /// or on a tick of its ticker: the host calls <see cref="Tick"/> for the ticking waits. The source holds the [In] / [Out] rows and the code. In Unity,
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
        /// run (see <see cref="ResetAndRun"/>). <paramref name="onEnd"/> gets the outputs if this run
        /// finishes (not when it stops or fails); the script's own members and events tell the rest
        /// (IsRunning, Stop, ProgressChanged). A compile error throws an <see cref="InvalidOperationException"/>.
        /// </summary>
        public void Run(TIn input, Action<TOut> onEnd = null)
        {
            Execution run = Prepare();
            run.Stop();
            OnEnd(run, onEnd);
            run.Start(ToRuntimeInputs(input));
            run.Advance();
        }

        /// <summary><see cref="TinyScript.Reset"/> (every variable back to default), then <see cref="Run"/>.</summary>
        public void ResetAndRun(TIn input, Action<TOut> onEnd = null)
        {
            Reset();
            Run(input, onEnd);
        }

        /// <summary>
        /// Like <see cref="Run"/>, in debug mode: the run pauses at each breakpoint it reaches, until it is
        /// continued. When the run has a pointer (paused, or set by hand), it plays on from there with
        /// these inputs instead of starting from the top.
        /// </summary>
        public void RunDebug(TIn input, Action<TOut> onEnd = null)
        {
            Execution run = Prepare();
            OnEnd(run, onEnd);
            run.Resume(ToRuntimeInputs(input), true);
            run.Advance();
        }

        /// <summary>Gives the run's ticking waits <paramref name="deltaTime"/> seconds (see <see cref="Execution.Tick"/>). Returns its status.</summary>
        public ExecutionStatus Tick(float deltaTime) => Execution?.Tick(deltaTime) ?? ExecutionStatus.NotStarted;
    }

    /// <summary>A coroutine without outputs takes a plain onEnd: coroutine.Run(input, () => Done()).</summary>
    public static class TinyCoroutineExtensions
    {
        public static void Run<TLang, TIn>(this TinyCoroutine<TLang, TIn, ValueTuple> c, TIn input, Action onEnd) where TLang : TinyLang, new() =>
            c.Run(input, _ => onEnd());

        public static void ResetAndRun<TLang, TIn>(this TinyCoroutine<TLang, TIn, ValueTuple> c, TIn input, Action onEnd) where TLang : TinyLang, new() =>
            c.ResetAndRun(input, _ => onEnd());

        public static void RunDebug<TLang, TIn>(this TinyCoroutine<TLang, TIn, ValueTuple> c, TIn input, Action onEnd) where TLang : TinyLang, new() =>
            c.RunDebug(input, _ => onEnd());
    }
}
