using Unity.Scripting.LifecycleManagement;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Tiny.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tiny
{
    /// <summary>
    /// Ticks every active coroutine run once per frame. In Play mode a single hidden, DontDestroyOnLoad
    /// GameObject drives it from Update with scaled Time.deltaTime; in Edit mode the editor drives it
    /// (Inspector runs). A run whose owner is destroyed is stopped; while its owner is a disabled
    /// Behaviour it doesn't tick (it is held, not paused).
    /// </summary>
    [AddComponentMenu("")]
    // Static caches and session state that may outlive a Play-mode change (runs are stopped on it).
    [NoAutoStaticsCleanup]
    public sealed class TinyRunner : MonoBehaviour
    {
        sealed class Entry
        {
            public Execution Run;
            public Object Owner;
            public bool HasOwner;
            public Action<Execution> OnEnd;
        }

        static readonly List<Entry> Active = new List<Entry>();
        static TinyRunner _driver;

        public static int ActiveCount => Active.Count;

        /// <summary>Starts ticking a started run. Registering the same run again replaces its entry.</summary>
        public static void Register(Execution run, Object owner, Action<Execution> onEnd = null)
        {
            Unregister(run);
            Active.Add(new Entry { Run = run, Owner = owner, HasOwner = !ReferenceEquals(owner, null), OnEnd = onEnd });
            if (Application.isPlaying && _driver == null)
            {
                var go = new GameObject("TinyRunner") { hideFlags = HideFlags.HideAndDontSave };
                DontDestroyOnLoad(go);
                _driver = go.AddComponent<TinyRunner>();
            }
        }

        public static void Unregister(Execution run) => Active.RemoveAll(e => e.Run == run);

        public static bool IsRegistered(Execution run) => Active.Exists(e => e.Run == run);

        /// <summary>Stops and forgets every run (leaving Play mode).</summary>
        public static void StopAll()
        {
            foreach (Entry e in Active.ToArray()) e.Run.Stop();
            Active.Clear();
        }

        /// <summary>One frame for every run. Public so the editor (and tests) can drive it.</summary>
        public static void TickAll(float deltaTime)
        {
            foreach (Entry e in Active.ToArray()) TickEntry(e, deltaTime);
        }

        /// <summary>One tick for one registered run (used to run a new run up to its first wait).</summary>
        public static void TickRun(Execution run, float deltaTime)
        {
            Entry e = Active.Find(x => x.Run == run);
            if (e != null) TickEntry(e, deltaTime);
        }

        static void TickEntry(Entry e, float deltaTime)
        {
            {
                Execution run = e.Run;
                if (e.HasOwner && e.Owner == null) run.Stop();
                else if (run.Status == ExecutionStatus.Running && !(e.Owner is Behaviour b && !b.isActiveAndEnabled))
                    run.Tick(deltaTime);
                if (run.Status == ExecutionStatus.Running) return;
                Active.Remove(e);
                e.OnEnd?.Invoke(run);
            }
        }

        void Update() => TickAll(Time.deltaTime);

        void OnDestroy()
        {
            if (_driver == this) _driver = null;
        }

        // ---- Unity yield instructions inside registered C# coroutines --------------------------

        static readonly FieldInfo WaitForSecondsField = typeof(WaitForSeconds).GetField("m_Seconds", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>
        /// Makes Unity yield instructions understood by the interpreter: WaitForSeconds becomes its
        /// seconds, an AsyncOperation waits until done, nested IEnumerators are wrapped too. Other
        /// instructions (WaitForEndOfFrame, a started Coroutine...) wait one frame.
        /// </summary>
        public static IEnumerator Adapt(IEnumerator routine) => routine == null ? null : new UnityYields(routine);

        sealed class UnityYields : IEnumerator
        {
            readonly IEnumerator _inner;
            object _current;

            public UnityYields(IEnumerator inner) => _inner = inner;

            public object Current => _current;

            public bool MoveNext()
            {
                if (!_inner.MoveNext()) return false;
                _current = Translate(_inner.Current);
                return true;
            }

            public void Reset() => _inner.Reset();

            static object Translate(object y)
            {
                switch (y)
                {
                    case null: return null;
                    case WaitForSeconds w: return WaitForSecondsField != null ? (object)(float)WaitForSecondsField.GetValue(w) : null;
                    case AsyncOperation op: return WaitWhileNotDone(op);
                    case UnityYields _: return y;
                    case ProgressReport _: return y;
                    case IEnumerator e: return new UnityYields(e);
                    default: return y is float || y is int || y is double ? y : null;
                }
            }

            static IEnumerator WaitWhileNotDone(AsyncOperation op)
            {
                while (!op.isDone) yield return null;
            }
        }
    }

    /// <summary>
    /// The handle of one coroutine run: yield it from a Unity coroutine to wait for the end. After the
    /// field's Run is called again (a restart), an old handle reports that it is no longer running.
    /// </summary>
    public sealed class TinyRun<TOut> : CustomYieldInstruction
    {
        readonly Execution _run;
        readonly TinyScriptField _field;
        readonly int _id;

        internal TinyRun(Execution run, TinyScriptField field)
        {
            _run = run;
            _field = field;
            _id = run?.RunId ?? -1;
        }

        bool IsThisRun => _run != null && _run.RunId == _id;
        ExecutionStatus Status => IsThisRun ? _run.Status : ExecutionStatus.Stopped;

        /// <summary>Started and not finished, including while waiting; false while paused.</summary>
        public bool IsRunning => Status == ExecutionStatus.Running && !_run.IsPaused;
        public bool IsPaused => Status == ExecutionStatus.Running && _run.IsPaused;
        public bool IsDone => Status == ExecutionStatus.Finished;
        /// <summary>Ended by a compile or runtime error (see the console), a Stop, or a restart.</summary>
        public bool Failed => _run == null || Status == ExecutionStatus.Failed;

        public override bool keepWaiting => Status == ExecutionStatus.Running;

        /// <summary>The outputs. Reading them before the run is done throws.</summary>
        public TOut Result
        {
            get
            {
                if (!IsDone) throw new InvalidOperationException("The TinyCoroutine run is not done");
                return (TOut)_field.PackOutputs(_run.GetOutputs());
            }
        }

        public void Pause()
        {
            if (IsThisRun) _run.Pause();
        }

        public void Continue()
        {
            if (IsThisRun) _run.Continue();
        }

        public void Stop()
        {
            if (IsThisRun) _run.Stop();
        }
    }
}
