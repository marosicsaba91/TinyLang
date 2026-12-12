using System;
using Tiny.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tiny
{
    /// <summary>
    /// A serialized, Inspector-editable script that runs to completion in one call: the Unity field of a
    /// core <see cref="TinyMethod{TLang,TIn,TOut}"/>. Waits and fork are compile errors.
    /// TIn / TOut: a tuple for several values (names optional), the plain type for one value,
    /// System.ValueTuple (alias it as None) for nothing.
    /// <code>public TinyUnityMethod&lt;UniLang, (Vector2 dir, bool crit), float&gt; damageFormula;</code>
    /// </summary>
    [Serializable]
    public class TinyUnityMethod<TLang, TIn, TOut> : TinyUnityScript where TLang : TinyLang, new()
    {
        protected override TinyScript CreateScript() => new TinyMethod<TLang, TIn, TOut>();

        /// <summary>The core method, with this field's code, [Ref] objects and breakpoints.</summary>
        public TinyMethod<TLang, TIn, TOut> Method => (TinyMethod<TLang, TIn, TOut>)Script;

        /// <summary>
        /// Runs the script from the top with real arguments and returns its outputs (see
        /// <see cref="TinyMethod{TLang,TIn,TOut}.Run"/>). When the code doesn't compile or fails at
        /// runtime, it logs the error (with <paramref name="context"/>) and returns default(TOut).
        /// </summary>
        public TOut Run(TIn input, Object context = null)
        {
            try
            {
                return Method.Run(input);
            }
            catch (InvalidOperationException e)
            {
                Debug.LogError(e.Message, context);
                return default;
            }
        }

        /// <summary><see cref="TinyScript.Reset"/> (every variable back to default), then <see cref="Run"/>.</summary>
        public TOut ResetAndRun(TIn input, Object context = null)
        {
            Method.Reset();
            return Run(input, context);
        }

        /// <summary>
        /// <see cref="TinyMethod{TLang,TIn,TOut}.RunDebug"/>: pauses at the breakpoints until continued
        /// (the Inspector's Play button, or Continue); <paramref name="onEnd"/> gets the outputs when it
        /// finishes. Errors are logged; <paramref name="owner"/> ties a paused run to an object: destroyed stops it.
        /// </summary>
        public void RunDebug(TIn input, Object owner = null, Action<TOut> onEnd = null)
        {
            TinyMethod<TLang, TIn, TOut> method = Method;
            if (!TryStart(() => method.RunDebug(input, onEnd), owner)) return;
            if (method.Status == ExecutionStatus.Running) Track(owner);
            else if (method.Status != ExecutionStatus.Finished) Debug.LogError(method.RuntimeProblem(), owner);
        }
    }

    /// <summary>
    /// A serialized, Inspector-editable script that runs over time: the Unity field of a core
    /// <see cref="TinyCoroutine{TLang,TIn,TOut}"/>. The field is the run's handle (IsRunning, Stop,
    /// ProgressChanged); onEnd gets the outputs when a run finishes: <c>training.Run(default, this, _ => ShowComplete());</c>
    /// </summary>
    [Serializable]
    public class TinyUnityCoroutine<TLang, TIn, TOut> : TinyUnityScript where TLang : TinyLang, new()
    {
        protected override TinyScript CreateScript() => new TinyCoroutine<TLang, TIn, TOut>();

        public TinyCoroutine<TLang, TIn, TOut> Coroutine => (TinyCoroutine<TLang, TIn, TOut>)Script;

        /// <summary>
        /// Starts the script from the top (see <see cref="TinyCoroutine{TLang,TIn,TOut}.Run"/>), run by the shared
        /// runner and tied to <paramref name="owner"/> (destroyed stops it, disabled holds it).
        /// </summary>
        public void Run(TIn input, Object owner = null, Action<TOut> onEnd = null)
        {
            TinyCoroutine<TLang, TIn, TOut> coroutine = Coroutine;
            if (TryStart(() => coroutine.Run(input, onEnd), owner)) Track(owner);
        }

        public void ResetAndRun(TIn input, Object owner = null, Action<TOut> onEnd = null)
        {
            Coroutine.Reset();
            Run(input, owner, onEnd);
        }

        /// <summary>
        /// Like <see cref="Run"/>, in debug mode: the run pauses at each breakpoint it reaches, until it
        /// is continued (the Inspector's Play button, or Continue). When the run has a pointer (paused,
        /// or set by hand in the Inspector), it plays on from there with these inputs.
        /// </summary>
        public void RunDebug(TIn input, Object owner = null, Action<TOut> onEnd = null)
        {
            TinyCoroutine<TLang, TIn, TOut> coroutine = Coroutine;
            if (TryStart(() => coroutine.RunDebug(input, onEnd), owner)) Track(owner);
        }
    }

    /// <summary>A coroutine field without outputs takes a plain onEnd: training.Run(default, this, OnTrainingComplete).</summary>
    public static class TinyUnityCoroutineExtensions
    {
        public static void Run<TLang, TIn>(this TinyUnityCoroutine<TLang, TIn, ValueTuple> c, TIn input, Object owner, Action onEnd) where TLang : TinyLang, new() =>
            c.Run(input, owner, _ => onEnd());

        public static void ResetAndRun<TLang, TIn>(this TinyUnityCoroutine<TLang, TIn, ValueTuple> c, TIn input, Object owner, Action onEnd) where TLang : TinyLang, new() =>
            c.ResetAndRun(input, owner, _ => onEnd());

        public static void RunDebug<TLang, TIn>(this TinyUnityCoroutine<TLang, TIn, ValueTuple> c, TIn input, Object owner, Action onEnd) where TLang : TinyLang, new() =>
            c.RunDebug(input, owner, _ => onEnd());
    }
}
