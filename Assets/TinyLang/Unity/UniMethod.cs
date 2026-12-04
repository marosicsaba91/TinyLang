using System;
using Tiny.Compiler;
using Tiny.Runtime;
using UnityEngine;

namespace Tiny
{
    /// <summary>
    /// A serialized, Inspector-editable script that runs to completion in one call (the Unity field
    /// form of <see cref="TinyMethod{TLang,TIn,TOut}"/>). Waits and fork are compile errors.
    /// TIn / TOut: a tuple for several values (names optional), the plain type for one value,
    /// System.ValueTuple (alias it as None) for nothing.
    /// <code>public UniMethod&lt;UniLang, (Vector2 dir, bool crit), float&gt; damageFormula;</code>
    /// </summary>
    [Serializable]
    public class UniMethod<TLang, TIn, TOut> : TinyScriptField where TLang : TinyLang, new()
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
        public TOut Run(TIn input, UnityEngine.Object context = null)
        {
            CompiledScript script = GetCompiled();
            if (script == null)
            {
                LogCompileProblem(context);
                return default;
            }
            Execution run = GetExecution(script);
            MethodRunner.Run(run, ToRuntimeInputs(InputShape.Unpack(input)));
            if (run.Status != ExecutionStatus.Finished)
            {
                Debug.LogError(RuntimeProblem(run), context);
                return default;
            }
            return (TOut)PackOutputs(run.GetOutputs());
        }

        /// <summary>
        /// Like <see cref="Run"/>, in debug mode, so the result may come later: the run pauses at each
        /// breakpoint it reaches, until it is continued (the Inspector's Pause button, or the handle's
        /// Continue). Returns a handle like <see cref="UniCoroutine{TLang,TIn,TOut}.Run"/>: yield it from a
        /// Unity coroutine, then read its Result. Without a breakpoint hit it is done at once.
        /// <paramref name="owner"/> ties the run to an object: destroyed stops it.
        /// </summary>
        public TinyRun<TOut> RunDebug(TIn input, UnityEngine.Object owner = null)
        {
            CompiledScript script = GetCompiled();
            if (script == null)
            {
                LogCompileProblem(owner);
                return new(null, this);
            }
            Execution run = StartDebugRun(input);
            run.RunToEnd();
            // Paused at a breakpoint: the runner logs a runtime error once it is continued and ends.
            if (run.Status == ExecutionStatus.Running) StartTicking(run, owner);
            else if (run.Status != ExecutionStatus.Finished) Debug.LogError(RuntimeProblem(run), owner);
            return new(run, this);
        }
    }

    /// <summary>
    /// A script that runs over frames: it may wait (WaitSeconds, WaitFrame, WaitUntil, blocking C#
    /// coroutines) and can be paused, stepped and stopped. <see cref="Run"/> returns a handle; the
    /// shared <see cref="TinyRunner"/> ticks the run once per frame. The Unity field form of
    /// <see cref="TinyCoroutine{TLang,TIn,TOut}"/>.
    /// </summary>
    [Serializable]
    public class UniCoroutine<TLang, TIn, TOut> : TinyScriptField where TLang : TinyLang, new()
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
        public TinyRun<TOut> Run(TIn input, UnityEngine.Object owner = null) => Begin(input, owner, false);

        /// <summary>
        /// Like <see cref="Run"/>, in debug mode: the run pauses at each breakpoint it reaches, until it
        /// is continued (the Inspector's Pause button, or the handle's Continue).
        /// </summary>
        public TinyRun<TOut> RunDebug(TIn input, UnityEngine.Object owner = null) => Begin(input, owner, true);

        TinyRun<TOut> Begin(TIn input, UnityEngine.Object owner, bool debug)
        {
            CompiledScript script = GetCompiled();
            if (script == null)
            {
                LogCompileProblem(owner);
                return new(null, this);
            }
            Execution run = debug ? StartDebugRun(input) : StartRun(input);
            StartTicking(run, owner);
            return new(run, this);
        }

        /// <summary>The handle of the current (or last) run.</summary>
        public TinyRun<TOut> Current => new(LastRun, this);

        public bool IsRunning => LastRun != null && LastRun.Status == ExecutionStatus.Running && !LastRun.IsPaused;
        public bool IsPaused => LastRun != null && LastRun.Status == ExecutionStatus.Running && LastRun.IsPaused;
        public void Pause() => LastRun?.Pause();
        public void Continue() => LastRun?.Continue();
        public void Stop() => LastRun?.Stop();
    }
}
