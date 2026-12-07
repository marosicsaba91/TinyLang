using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Tiny.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;
using Unity.Scripting.LifecycleManagement;

namespace Tiny
{
    /// <summary>
    /// Ticks every active coroutine run once per frame. In Play mode a single hidden, DontDestroyOnLoad
    /// GameObject drives it from Update with scaled Time.deltaTime; in Edit mode the editor drives it
    /// (Inspector runs). A run whose owner is destroyed is stopped; while its owner is a disabled
    /// Behaviour it doesn't tick (it is held, not paused).
    /// </summary>
    [AddComponentMenu("")]
    public sealed partial class TinyRunner : MonoBehaviour
    {
        sealed class Entry
        {
            public Execution run;
            public Object owner;
            public bool hasOwner;
            public Action<Execution> onEnd;
        }

        [AutoStaticsCleanup]
        static readonly List<Entry> active = new();
        [AutoStaticsCleanup]
        static TinyRunner _driver;

        public static int ActiveCount => active.Count;

        /// <summary>Starts ticking a started run. Registering the same run again replaces its entry.</summary>
        public static void Register(Execution run, Object owner, Action<Execution> onEnd = null)
        {
            Unregister(run);
            active.Add(new()
                { run = run, owner = owner, hasOwner = !ReferenceEquals(owner, null), onEnd = onEnd });
            if (Application.isPlaying && _driver == null)
            {
                // Not DontSave: a DontSave object outlives Play mode, and every leftover driver would tick the runs again.
                GameObject go = new GameObject("TinyRunner") { hideFlags = HideFlags.HideInHierarchy | HideFlags.NotEditable };
                DontDestroyOnLoad(go);
                _driver = go.AddComponent<TinyRunner>();
            }
        }

        public static void Unregister(Execution run) => active.RemoveAll(e => e.run == run);

        public static bool IsRegistered(Execution run) => active.Exists(e => e.run == run);

        /// <summary>Stops and forgets every run (leaving Play mode).</summary>
        public static void StopAll()
        {
            foreach (Entry e in active.ToArray()) e.run.Stop();
            active.Clear();
        }

        /// <summary>One frame for every run. Public so the editor (and tests) can drive it.</summary>
        public static void TickAll(float deltaTime)
        {
            foreach (Entry e in active.ToArray()) TickEntry(e, deltaTime);
        }

        /// <summary>One tick for one registered run (used to run a new run up to its first wait).</summary>
        public static void TickRun(Execution run, float deltaTime)
        {
            Entry e = active.Find(x => x.run == run);
            if (e != null) TickEntry(e, deltaTime);
        }

        static void TickEntry(Entry e, float deltaTime)
        {
            {
                Execution run = e.run;
                if (e.hasOwner && e.owner == null) run.Stop();
                else if (run.Status == ExecutionStatus.Running && !(e.owner is Behaviour b && !b.isActiveAndEnabled))
                    run.Tick(deltaTime);
                if (run.Status == ExecutionStatus.Running) return;
                active.Remove(e);
                e.onEnd?.Invoke(run);
            }
        }

        void Update()
        {
            if (_driver == this) TickAll(Time.deltaTime);
        }

        void OnDestroy()
        {
            if (_driver == this) _driver = null;
        }

        // ---- Unity yield instructions inside registered C# coroutines --------------------------

        [NoAutoStaticsCleanup]
        static readonly FieldInfo waitForSecondsField = typeof(WaitForSeconds).GetField("m_Seconds", BindingFlags.Instance | BindingFlags.NonPublic);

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
                    case WaitForSeconds w: return waitForSecondsField != null ? (object)(float)waitForSecondsField.GetValue(w) : null;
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
    /// The handle of one coroutine run, or of a debug method run (UniMethod.RunDebug): yield it from a
    /// Unity coroutine to wait for the end. After the field's Run is called again (a restart), an old
    /// handle reports that it is no longer running.
    /// </summary>
    public sealed class TinyRun<TOut> : CustomYieldInstruction
    {
        readonly Execution _run;
        readonly TinyScript _field;
        readonly int _id;

        internal TinyRun(Execution run, TinyScript field)
        {
            _run = run;
            _field = field;
            _id = run?.RunId ?? -1;
        }

        bool IsCurrentRun => _run != null && _run.RunId == _id;
        ExecutionStatus Status => IsCurrentRun ? _run.Status : ExecutionStatus.Stopped;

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
                if (!IsDone) throw new InvalidOperationException("The UniCoroutine run is not done");
                return (TOut)_field.PackOutputs(_run.GetOutputs());
            }
        }

        public void Pause()
        {
            if (IsCurrentRun) _run.Pause();
        }

        /// <summary>Continues a paused run. A method run (UniMethod.RunDebug) runs on at once, to its end or the next breakpoint.</summary>
        public void Continue()
        {
            if (!IsCurrentRun) return;
            if (_run.Program.kind == Tiny.Compiler.ScriptKind.Method) _run.RunToEnd();
            else _run.Continue();
        }

        public void Stop()
        {
            if (IsCurrentRun) _run.Stop();
        }
    }
}
