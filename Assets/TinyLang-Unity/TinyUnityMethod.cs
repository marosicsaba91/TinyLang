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
        /// (the Inspector's Play button, or the method's Continue). Yield the returned method from a Unity
        /// coroutine, then read its Result. Errors are logged; <paramref name="owner"/> ties a paused run
        /// to an object: destroyed stops it.
        /// </summary>
        public TinyMethod<TLang, TIn, TOut> RunDebug(TIn input, Object owner = null)
        {
            TinyMethod<TLang, TIn, TOut> method = Method;
            if (!TryStart(() => method.RunDebug(input), owner)) return method;
            if (method.Status == ExecutionStatus.Running) StartTicking(owner);
            else if (method.Status != ExecutionStatus.Finished) Debug.LogError(method.RuntimeProblem(), owner);
            return method;
        }
    }

    /// <summary>
    /// A serialized, Inspector-editable script that runs over frames: the Unity field of a core
    /// <see cref="TinyCoroutine{TLang,TIn,TOut}"/>. The shared <see cref="TinyRunner"/> ticks its run
    /// once per frame.
    /// </summary>
    [Serializable]
    public class TinyUnityCoroutine<TLang, TIn, TOut> : TinyUnityScript where TLang : TinyLang, new()
    {
        protected override TinyScript CreateScript() => new TinyCoroutine<TLang, TIn, TOut>();

        /// <summary>The core coroutine, with this field's code, [Ref] objects and breakpoints: its Progress, ProgressChanged, IsRunning, Result...</summary>
        public TinyCoroutine<TLang, TIn, TOut> Coroutine => (TinyCoroutine<TLang, TIn, TOut>)Script;

        /// <summary>
        /// Starts the script from the beginning (a run in progress stops; there is no queue). The
        /// variables keep their values from the last run (see <see cref="ResetAndRun"/>). Like
        /// StartCoroutine, it runs right away until the first wait, then once per frame. Returns the
        /// coroutine: yield it from a Unity coroutine, then read its Result. A compile error is logged.
        /// <paramref name="owner"/> ties the run to an object: destroyed stops it, a disabled Behaviour holds it.
        /// </summary>
        public TinyCoroutine<TLang, TIn, TOut> Run(TIn input, Object owner = null)
        {
            TinyCoroutine<TLang, TIn, TOut> coroutine = Coroutine;
            if (TryStart(() => coroutine.Run(input), owner)) StartTicking(owner);
            return coroutine;
        }

        /// <summary><see cref="TinyScript.Reset"/> (every variable back to default), then <see cref="Run"/>.</summary>
        public TinyCoroutine<TLang, TIn, TOut> ResetAndRun(TIn input, Object owner = null)
        {
            Coroutine.Reset();
            return Run(input, owner);
        }

        /// <summary>
        /// Like <see cref="Run"/>, in debug mode: the run pauses at each breakpoint it reaches, until it
        /// is continued (the Inspector's Play button, or the coroutine's Continue). When the run has a
        /// pointer (paused, or set by hand in the Inspector), it plays on from there with these inputs.
        /// </summary>
        public TinyCoroutine<TLang, TIn, TOut> RunDebug(TIn input, Object owner = null)
        {
            TinyCoroutine<TLang, TIn, TOut> coroutine = Coroutine;
            if (TryStart(() => coroutine.RunDebug(input), owner)) StartTicking(owner);
            return coroutine;
        }
    }
}
