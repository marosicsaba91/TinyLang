using System;
using Tiny.Compiler;
using Tiny.Runtime;
using UnityEngine;

namespace Tiny
{
    /// <summary>
    /// A script that runs to completion in one call. Waits and fork are compile errors.
    /// TIn / TOut: a tuple for several values (names optional), the plain type for one value,
    /// System.ValueTuple (alias it as None) for nothing.
    /// <code>public TinyMethod&lt;CombatLang, (Vector2 dir, bool crit), float&gt; damageFormula;</code>
    /// </summary>
    [Serializable]
    public class TinyMethod<TLang, TIn, TOut> : TinyScriptField where TLang : TinyLang, new()
    {
        public override Type LanguageType => typeof(TLang);
        public override Type InputType => typeof(TIn);
        public override Type OutputType => typeof(TOut);
        public override ScriptKind Kind => ScriptKind.Method;

        /// <summary>
        /// Runs the script with real arguments and returns its outputs. When the code doesn't compile
        /// or fails at runtime, it logs an error (with <paramref name="context"/>) and returns
        /// default(TOut).
        /// </summary>
        /// <summary>
        /// Runs the script like <see cref="Run"/>, but never logs: for scripts called many times per frame
        /// (a curve sampled at 200 points). False (and default(TOut)) when nothing compiles or the run fails;
        /// the Inspector shows why.
        /// </summary>
        public bool TryRun(TIn input, out TOut output)
        {
            output = default;
            CompiledScript script = GetRunnable();
            if (script == null) return false;
            // While an Inspector run of this field is paused (being stepped), sample on a side run so it isn't disturbed.
            Execution run = LastRun != null && LastRun.Status == ExecutionStatus.Running ? GetScratchExecution(script) : GetExecution(script);
            MethodRunner.Run(run, ToRuntimeInputs(InputShape.Unpack(input)));
            if (run.Status != ExecutionStatus.Finished) return false;
            output = (TOut)PackOutputs(run.GetOutputs());
            return true;
        }

        public TOut Run(TIn input, UnityEngine.Object context = null)
        {
            CompiledScript script = GetRunnableForRun(context);
            if (script == null) return default;
            Execution run = GetExecution(script);
            MethodRunner.Run(run, ToRuntimeInputs(InputShape.Unpack(input)));
            if (run.Status != ExecutionStatus.Finished)
            {
                BuildSource(inputs, outputs, code, out int header);
                RuntimeError e = run.Error;
                Debug.LogError(e == null
                    ? "TinyLang: the run didn't finish"
                    : $"TinyLang runtime error. {Describe(e.Span.Line, header)}: {e.Message}", context);
                return default;
            }
            return (TOut)PackOutputs(run.GetOutputs());
        }
    }

    /// <summary>
    /// A script that runs over frames: it may wait (WaitSeconds, WaitFrame, WaitUntil, blocking C#
    /// coroutines) and can be paused, stepped and stopped. <see cref="Run"/> returns a handle; the
    /// shared <see cref="TinyRunner"/> ticks the run once per frame.
    /// </summary>
    [Serializable]
    public class TinyCoroutine<TLang, TIn, TOut> : TinyScriptField where TLang : TinyLang, new()
    {
        public override Type LanguageType => typeof(TLang);
        public override Type InputType => typeof(TIn);
        public override Type OutputType => typeof(TOut);
        public override ScriptKind Kind => ScriptKind.Coroutine;

        /// <summary>
        /// Starts the script from the beginning (a run in progress restarts; there is no queue). Like
        /// StartCoroutine, it runs right away until the first wait, then once per frame.
        /// <paramref name="owner"/> ties the run to an object: destroyed stops it, a disabled Behaviour holds it.
        /// </summary>
        public TinyRun<TOut> Run(TIn input, UnityEngine.Object owner = null)
        {
            CompiledScript script = GetRunnableForRun(owner);
            if (script == null) return new TinyRun<TOut>(null, this);
            Execution run = GetExecution(script);
            run.Start(ToRuntimeInputs(InputShape.Unpack(input)));
            StartTicking(run, owner);
            return new TinyRun<TOut>(run, this);
        }

        /// <summary>The handle of the current (or last) run.</summary>
        public TinyRun<TOut> Current => new TinyRun<TOut>(LastRun, this);

        public bool IsRunning => LastRun != null && LastRun.Status == ExecutionStatus.Running && !LastRun.IsPaused;
        public bool IsPaused => LastRun != null && LastRun.Status == ExecutionStatus.Running && LastRun.IsPaused;
        public void Pause() => LastRun?.Pause();
        public void Continue() => LastRun?.Continue();
        public void Stop() => LastRun?.Stop();
    }
}
