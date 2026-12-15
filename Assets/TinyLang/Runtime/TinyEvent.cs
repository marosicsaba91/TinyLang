using System;
using Tiny.Compiler;
using Tiny.Runtime;

namespace Tiny
{
    /// <summary>
    /// A script that runs over time while something listens, and tells C# when something happened, usable from any
    /// C# host. It has no inputs. Its code starts over each time it ends (an implicit loop), so every way through it
    /// must wait (a compile error otherwise). 'invoke' raises <see cref="Invoked"/> with the current out values,
    /// from the main code or a fork. The first listener (or <see cref="StartRun"/>) starts it; after the last one
    /// leaves, the current round (its forks too) finishes and it doesn't start over. A listener that comes before
    /// that keeps it going. A timer that never halts is a 'fork loop' inside the code.
    /// <code>
    /// TinyEvent&lt;TinyLang, int&gt; hits = new("link Counter c\nout int n\nwait UntilChange(c)\nn = c\ninvoke");
    /// hits.Invoked += n => Log(n);
    /// </code>
    /// Its ticking waits are ticked like a TinyCoroutine's (<see cref="Tick"/>, or a shared ticker). In Unity,
    /// use the serialized TinyUnityEvent field.
    /// </summary>
    public class TinyEvent<TLang, TOut> : TinyScript<TLang, ValueTuple, TOut> where TLang : TinyLang, new()
    {
        Action<TOut> _invoked;

        public TinyEvent() { }

        public TinyEvent(string source)
        {
            Source = source;
        }

        public override ScriptKind Kind => ScriptKind.Event;

        /// <summary>Raised by 'invoke' with the out values. Adding a listener starts the code when it doesn't run; a compile error throws an <see cref="InvalidOperationException"/>.</summary>
        public event Action<TOut> Invoked
        {
            add
            {
                _invoked += value;
                StartRun();
            }
            remove => _invoked -= value;
        }

        /// <summary>Something listens to <see cref="Invoked"/>: the code starts over when it ends.</summary>
        public virtual bool IsObserved => _invoked != null;

        /// <summary>How many listeners <see cref="Invoked"/> has.</summary>
        public override int ListenerCount => _invoked?.GetInvocationList().Length ?? 0;

        /// <summary>
        /// Starts a run unless one goes (paused included). Without listeners it halts at the end of that pass. A
        /// compile error throws an <see cref="InvalidOperationException"/>.
        /// </summary>
        public void StartRun()
        {
            if (Status == ExecutionStatus.Running) return;
            Execution run = Prepare();
            run.Start();
            run.Advance();
        }

        protected override void Created(Execution run)
        {
            run.Repeats = () => IsObserved;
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

        /// <summary>Raised by 'invoke'. Adding a listener starts the code when it doesn't run; a compile error throws an <see cref="InvalidOperationException"/>.</summary>
        public new event Action Invoked
        {
            add
            {
                _invoked += value;
                StartRun();
            }
            remove => _invoked -= value;
        }

        public override bool IsObserved => base.IsObserved || _invoked != null;

        public override int ListenerCount => base.ListenerCount + (_invoked?.GetInvocationList().Length ?? 0);

        protected override void Raise(ValueTuple outputs)
        {
            base.Raise(outputs);
            _invoked?.Invoke();
        }
    }
}
