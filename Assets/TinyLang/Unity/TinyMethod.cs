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
    /// A script that runs over frames and may wait (section 5 of the design). This is the shell:
    /// the coroutine runner (waits, pause, fork) comes in a later step, so for now Run executes until
    /// the end or until the first wait, which reports that the runner is missing.
    /// </summary>
    [Serializable]
    public class TinyCoroutine<TLang, TIn, TOut> : TinyScriptField where TLang : TinyLang, new()
    {
        public override Type LanguageType => typeof(TLang);
        public override Type InputType => typeof(TIn);
        public override Type OutputType => typeof(TOut);
        public override ScriptKind Kind => ScriptKind.Coroutine;

        public TinyRun<TOut> Run(TIn input, UnityEngine.Object context = null)
        {
            CompiledScript script = GetCompiled();
            if (script == null)
            {
                LogCompileProblem(context);
                return new TinyRun<TOut>(null, this);
            }
            Execution run = GetExecution(script);
            MethodRunner.Run(run, ToRuntimeInputs(InputShape.Unpack(input)));
            if (run.Status == ExecutionStatus.Failed && run.Error != null)
            {
                BuildSource(inputs, outputs, code, out int header);
                Debug.LogError($"TinyLang runtime error. {Describe(run.Error.Span.Line, header)}: {run.Error.Message}", context);
            }
            return new TinyRun<TOut>(run, this);
        }
    }

    /// <summary>The handle of a coroutine run. Yield it from a Unity coroutine to wait for it.</summary>
    public sealed class TinyRun<TOut> : CustomYieldInstruction
    {
        readonly Execution _run;
        readonly TinyScriptField _field;

        internal TinyRun(Execution run, TinyScriptField field)
        {
            _run = run;
            _field = field;
        }

        public bool IsRunning => _run != null && _run.Status == ExecutionStatus.Running;
        public bool IsPaused => false;
        public bool IsDone => _run != null && _run.Status == ExecutionStatus.Finished;
        public bool Failed => _run == null || _run.Status == ExecutionStatus.Failed;

        public override bool keepWaiting => IsRunning;

        /// <summary>The outputs. Reading them before the run is done throws.</summary>
        public TOut Result
        {
            get
            {
                if (!IsDone) throw new InvalidOperationException("The run is not done yet");
                return (TOut)_field.PackOutputs(_run.GetOutputs());
            }
        }

        public void Stop() => _run?.Stop();
    }
}
