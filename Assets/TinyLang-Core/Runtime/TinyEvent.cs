using System;
using Tiny.Compiler;
using Tiny.Runtime;

namespace Tiny
{
    /// <summary>A TinyEvent, without its type arguments: what the Inspector needs to start it like C# does.</summary>
    public interface IBroadcaster
    {
        bool IsBroadcasting { get; }
        void StartBroadcast(bool debug = false);
        void StopBroadcast();
    }

    /// <summary>
    /// A script that runs over time and tells C# when something happened, usable from any C# host. It has no inputs.
    /// <see cref="StartBroadcast"/> starts it; while broadcasting, its main code starts over after each pass, so every
    /// way through the main code must wait (outside forks), and each fork needs a task variable that is waited for
    /// before the pass ends (compile errors otherwise). <see cref="StopBroadcast"/> lets the current pass finish;
    /// <see cref="TinyScript.Stop"/> ends it at once. 'invoke' raises <see cref="Invoked"/> with the current out
    /// values, from the main code or a fork. Listeners don't start or stop anything: the code reads their count as
    /// 'subscribers' (wait until subscribers > 0).
    /// <code>
    /// TinyEvent&lt;TinyLang, int&gt; hits = new("link Counter c\nout int n\nwait until change c\nn = c\ninvoke");
    /// hits.Invoked += n => Log(n);
    /// hits.StartBroadcast();
    /// </code>
    /// Its ticking waits are ticked like a TinyCoroutine's (<see cref="Tick"/>, or a shared ticker). In Unity,
    /// use the serialized TinyUnityEvent field.
    /// </summary>
    public class TinyEvent<TLang, TOut> : TinyScript<TLang, ValueTuple, TOut>, IBroadcaster where TLang : TinyLang, new()
    {
        Action<TOut> _invoked;
        bool _broadcasting;

        public TinyEvent() { }

        public TinyEvent(string source)
        {
            Source = source;
        }

        public override ScriptKind Kind => ScriptKind.Event;

        /// <summary>Raised by 'invoke' with the out values.</summary>
        public event Action<TOut> Invoked
        {
            add
            {
                _invoked += value;
                ListenersChanged();
            }
            remove
            {
                _invoked -= value;
                ListenersChanged();
            }
        }

        /// <summary>How many listeners <see cref="Invoked"/> has: the code's 'subscribers'.</summary>
        public override int ListenerCount => _invoked?.GetInvocationList().Length ?? 0;

        /// <summary>The main code starts over after each pass: between <see cref="StartBroadcast"/> and <see cref="StopBroadcast"/> (or the run's end).</summary>
        public bool IsBroadcasting => _broadcasting;

        /// <summary>
        /// Starts broadcasting: starts a run unless one goes (paused included), and lets the main code start over
        /// after each pass. <paramref name="debug"/> pauses it at breakpoints (the Inspector's play button). A compile
        /// error throws an <see cref="InvalidOperationException"/>.
        /// </summary>
        public void StartBroadcast(bool debug = false)
        {
            if (Status != ExecutionStatus.Running)
            {
                Execution run = Prepare();
                if (debug) run.StartDebug();
                else run.Start();
                run.SetSubscribers(ListenerCount);
                _broadcasting = true;
                run.Advance();
            }
            else _broadcasting = true;
        }

        /// <summary>Stops broadcasting: the current pass (its forks too) finishes, then the run ends.</summary>
        public void StopBroadcast() => _broadcasting = false;

        protected void ListenersChanged() => Execution?.SetSubscribers(ListenerCount);

        protected override void Created(Execution run)
        {
            run.Repeats = () => _broadcasting;
            run.Ended += _ => _broadcasting = false;
            run.Invoked += r => Raise((TOut)PackOutputs(r.GetOutputs()));
        }

        protected virtual void Raise(TOut outputs) => _invoked?.Invoke(outputs);

        /// <summary>Gives the run's ticking waits <paramref name="deltaTime"/> seconds (see <see cref="Execution.Tick"/>). Returns its status.</summary>
        public ExecutionStatus Tick(float deltaTime) => Execution?.Tick(deltaTime) ?? ExecutionStatus.NotStarted;
    }

    /// <summary>A <see cref="TinyEvent{TLang,TOut}"/> without outputs: its listeners take no parameter.</summary>
    public class TinyEvent<TLang> : TinyEvent<TLang, ValueTuple> where TLang : TinyLang, new()
    {
        Action _invoked;

        public TinyEvent() { }

        public TinyEvent(string source) : base(source) { }

        /// <summary>Raised by 'invoke'.</summary>
        public new event Action Invoked
        {
            add
            {
                _invoked += value;
                ListenersChanged();
            }
            remove
            {
                _invoked -= value;
                ListenersChanged();
            }
        }

        public override int ListenerCount => base.ListenerCount + (_invoked?.GetInvocationList().Length ?? 0);

        protected override void Raise(ValueTuple outputs)
        {
            base.Raise(outputs);
            _invoked?.Invoke();
        }
    }
}
