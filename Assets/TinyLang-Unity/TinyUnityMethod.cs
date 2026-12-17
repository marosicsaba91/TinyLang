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

        /// <summary>The core method, with this field's code, link objects and breakpoints.</summary>
        public TinyMethod<TLang, TIn, TOut> Method => (TinyMethod<TLang, TIn, TOut>)Script;

        /// <summary>
        /// Runs the script from the top with real arguments and returns its outputs (see
        /// <see cref="TinyMethod{TLang,TIn,TOut}.Run"/>). When the code doesn't compile or fails at
        /// runtime, it logs the error (with <paramref name="context"/>) and returns default(TOut).
        /// </summary>
        public TOut Run(TIn input, Object context = null)
        {
            TryRun(input, out TOut output, context);
            return output;
        }

        /// <summary>
        /// Like <see cref="Run"/>, but tells whether it worked: false when the code doesn't compile or fails at
        /// runtime (the error is logged and <paramref name="output"/> is default(TOut)).
        /// </summary>
        public bool TryRun(TIn input, out TOut output, Object context = null)
        {
            try
            {
                output = Method.Run(input);
                return true;
            }
            catch (InvalidOperationException e)
            {
                Debug.LogError(e.Message, context);
                output = default;
                return false;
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

namespace Tiny
{
    /// <summary>
    /// A serialized, Inspector-editable value computed from its links: the Unity field of a core
    /// <see cref="TinyObservable{TLang,TOut}"/>. While something listens to <see cref="OnChanged"/> it runs again
    /// when an IChanging link changes. Errors are logged; a failed read gives default(TOut).
    /// <code>[SerializeField] TinyUnityObservable&lt;UniLang, bool&gt; isOpen;  isOpen.OnChanged += () => door.SetActive(isOpen.Value);</code>
    /// </summary>
    [Serializable]
    public class TinyUnityObservable<TLang, TOut> : TinyUnityScript where TLang : TinyLang, new()
    {
        protected override TinyScript CreateScript()
        {
            TinyObservable<TLang, TOut> observable = new();
            observable.Failed += message => Debug.LogError(message);
            return observable;
        }

        public TinyObservable<TLang, TOut> Observable => (TinyObservable<TLang, TOut>)Script;

        /// <summary>See <see cref="TinyObservable{TLang,TOut}.OnChanged"/>.</summary>
        public event Action OnChanged
        {
            add => Observable.OnChanged += value;
            remove => Observable.OnChanged -= value;
        }

        /// <summary>See <see cref="TinyObservable{TLang,TOut}.Value"/>.</summary>
        public TOut Value => Logged(() => Observable.Value);

        /// <summary>See <see cref="TinyObservable{TLang,TOut}.Recompute"/>.</summary>
        public TOut Recompute() => Logged(Observable.Recompute);

        static TOut Logged(Func<TOut> read)
        {
            try
            {
                return read();
            }
            catch (InvalidOperationException e)
            {
                Debug.LogError(e.Message);
                return default;
            }
        }
    }

    /// <summary>
    /// A serialized, Inspector-editable script that runs over time and invokes its outputs: the Unity field of a
    /// core <see cref="TinyEvent{TLang,TOut}"/>, run by the shared runner. Nothing happens until StartBroadcast.
    /// <code>[SerializeField] TinyUnityEvent&lt;UniLang, (float out1, bool out2)&gt; trigger;  trigger.Invoked += o => ...;  trigger.StartBroadcast(this);</code>
    /// </summary>
    [Serializable]
    public class TinyUnityEvent<TLang, TOut> : TinyUnityScript where TLang : TinyLang, new()
    {
        protected override TinyScript CreateScript() => new TinyEvent<TLang, TOut>();

        public TinyEvent<TLang, TOut> Event => (TinyEvent<TLang, TOut>)Script;

        /// <summary>See <see cref="TinyEvent{TLang,TOut}.Invoked"/>.</summary>
        public event Action<TOut> Invoked
        {
            add => Event.Invoked += value;
            remove => Event.Invoked -= value;
        }

        /// <summary>
        /// See <see cref="TinyEvent{TLang,TOut}.StartBroadcast"/>. A run it starts is handed to the shared runner
        /// (stopped when <paramref name="owner"/> is destroyed, held while it is disabled), which logs its runtime
        /// errors; a compile error is logged.
        /// </summary>
        public void StartBroadcast(Object owner = null)
        {
            bool running = Script.Status == ExecutionStatus.Running;
            if (TryStart(() => Event.StartBroadcast(), owner) && !running) Track(owner);
        }

        /// <summary>See <see cref="TinyEvent{TLang,TOut}.StopBroadcast"/>.</summary>
        public void StopBroadcast() => Event.StopBroadcast();
    }

    /// <summary>A <see cref="TinyUnityEvent{TLang,TOut}"/> without outputs: <c>[SerializeField] TinyUnityEvent&lt;UniLang&gt; ping;  ping.Invoked += OnPing;</c></summary>
    [Serializable]
    public class TinyUnityEvent<TLang> : TinyUnityEvent<TLang, ValueTuple> where TLang : TinyLang, new()
    {
        protected override TinyScript CreateScript() => new TinyEvent<TLang>();

        public new TinyEvent<TLang> Event => (TinyEvent<TLang>)Script;

        /// <summary>See <see cref="TinyEvent{TLang}.Invoked"/>.</summary>
        public new event Action Invoked
        {
            add => Event.Invoked += value;
            remove => Event.Invoked -= value;
        }
    }
}
