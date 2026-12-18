using System;
using System.Collections.Generic;
using Tiny.Compiler;
using Tiny.Runtime;

namespace Tiny
{
    /// <summary>
    /// A value a script computes from its links, usable from any C# host. It has no inputs; its out rows are
    /// the value (a tuple for several). While something listens to <see cref="OnChanged"/>, it listens to its
    /// IChanging links and runs again at once when one changes, raising OnChanged only when the value changed.
    /// Waits, fork and changing its links are compile errors. Two links that change in one action run it twice.
    /// <code>
    /// TinyObservable&lt;TinyLang, bool&gt; isOpen = new("link Flag a\nlink Flag b\nout bool open = a | b");
    /// isOpen.OnChanged += open => door.SetOpen(open);
    /// </code>
    /// It is not a shared state: to hand its value to other scripts, set a state from OnChanged.
    /// In Unity, use the serialized TinyUnityObservable field.
    /// </summary>
    public class TinyObservable<TLang, TOut> : TinyScript<TLang, ValueTuple, TOut> where TLang : TinyLang, new()
    {
        Action<TOut> _onChanged;
        readonly List<IChanging> _links = [];
        TOut _value;
        bool _running, _dirty;

        public TinyObservable() { }

        public TinyObservable(string source)
        {
            Source = source;
        }

        public override ScriptKind Kind => ScriptKind.Observable;

        /// <summary>
        /// Raised with the new value when a run gives another value than the one before. The first listener makes it run once (the
        /// value is fresh, nothing is raised) and listen to its links; after the last one leaves it doesn't listen.
        /// </summary>
        public event Action<TOut> OnChanged
        {
            add
            {
                bool first = _onChanged == null;
                _onChanged += value;
                if (first && _onChanged != null) Refresh(false);
            }
            remove
            {
                _onChanged -= value;
                if (_onChanged == null) Unlisten();
            }
        }

        /// <summary>Something listens to <see cref="OnChanged"/>: the value is kept up to date.</summary>
        public bool IsObserved => _onChanged != null;

        /// <summary>How many listeners <see cref="OnChanged"/> has.</summary>
        public override int ListenerCount => _onChanged?.GetInvocationList().Length ?? 0;

        /// <summary>
        /// A run that a link's change or the first listener started failed (a compile or runtime error, as one
        /// message); the value stays the last one. Without a handler, the error throws.
        /// </summary>
        public event Action<string> Failed;

        /// <summary>The value: kept up to date while observed, otherwise it runs now. An error throws an <see cref="InvalidOperationException"/>.</summary>
        public TOut Value => IsObserved ? _value : Recompute();

        /// <summary>Runs it now and returns the value; while observed, a changed value raises <see cref="OnChanged"/>. An error throws an <see cref="InvalidOperationException"/>.</summary>
        public TOut Recompute()
        {
            TOut value = RunOnce();
            Store(value, IsObserved);
            return value;
        }

        TOut RunOnce()
        {
            Execution run = Prepare();
            _running = true;
            try
            {
                run.Start();
                run.RunToEnd();
            }
            finally
            {
                _running = false;
            }
            if (IsObserved) Listen(run);
            if (run.Status != ExecutionStatus.Finished) throw new InvalidOperationException(RuntimeProblem());
            return (TOut)PackOutputs(run.GetOutputs());
        }

        void Store(TOut value, bool raise)
        {
            bool changed = !EqualityComparer<TOut>.Default.Equals(value, _value);
            _value = value;
            if (changed && raise) _onChanged?.Invoke(value);
        }

        void Refresh(bool raise)
        {
            do
            {
                _dirty = false;
                try
                {
                    Store(RunOnce(), raise);
                }
                catch (InvalidOperationException e)
                {
                    if (Failed == null) throw;
                    Failed(e.Message);
                }
            } while (_dirty && IsObserved);
        }

        void LinkChanged()
        {
            if (_running) _dirty = true;
            else Refresh(true);
        }

        /// <summary>Listens to the IChanging objects of the run's link rows (again after every run: the Inspector may have changed them).</summary>
        void Listen(Execution run)
        {
            Unlisten();
            foreach (VariableSymbol v in run.Program.variables)
                if (v.isRef && v.kind == VariableKind.Local && run.refs.TryGetValue(v.name, out object value) && value is IChanging link && !_links.Contains(link))
                {
                    link.OnChanged += LinkChanged;
                    _links.Add(link);
                }
        }

        void Unlisten()
        {
            foreach (IChanging link in _links) link.OnChanged -= LinkChanged;
            _links.Clear();
        }
    }
}
