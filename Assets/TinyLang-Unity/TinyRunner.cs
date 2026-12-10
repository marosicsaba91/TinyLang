using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Tiny.Runtime;
using UnityEngine;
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
		sealed record Entry(Execution Run, UnityEngine.Object Owner, bool HasOwner, Action<Execution> OnEnd);

		[AutoStaticsCleanup] static readonly List<Entry> _active = [];
		[AutoStaticsCleanup] static TinyRunner _driver;

		public static int ActiveCount => _active.Count;

		public static void Register(Execution run, UnityEngine.Object owner, Action<Execution> onEnd = null)
		{
			Unregister(run);
			_active.Add(new Entry(run, owner, !ReferenceEquals(owner, null), onEnd));
			if (Application.isPlaying && _driver == null)
			{
				// Not DontSave: a DontSave object outlives Play mode, and every leftover driver would tick the runs again.
				GameObject go = new("TinyRunner") { hideFlags = HideFlags.HideInHierarchy | HideFlags.NotEditable };
				DontDestroyOnLoad(go);
				_driver = go.AddComponent<TinyRunner>();
			}
		}

		public static void Unregister(Execution run) => _active.RemoveAll(e => e.Run == run);

		public static bool IsRegistered(Execution run) => _active.Exists(e => e.Run == run);

		public static void StopAll()
		{
			foreach (Entry e in _active.ToArray()) e.Run.Stop();
			_active.Clear();
		}

		public static void TickAll(float deltaTime)
		{
			foreach (Entry e in _active.ToArray())
				TickEntry(e, deltaTime);
		}

		/// <summary>One tick for one registered run (used to run a new run up to its first wait).</summary>
		public static void TickRun(Execution run, float deltaTime)
		{
			Entry e = _active.Find(x => x.Run == run);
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
				_active.Remove(e);
				e.OnEnd?.Invoke(run);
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

		[NoAutoStaticsCleanup] static readonly FieldInfo _waitForSecondsField =
			typeof(WaitForSeconds).GetField("m_Seconds", BindingFlags.Instance | BindingFlags.NonPublic);

		/// <summary>
		/// Makes Unity yield instructions understood by the interpreter: WaitForSeconds becomes its
		/// seconds, an AsyncOperation waits until done, nested IEnumerators are wrapped too. Other
		/// instructions (WaitForEndOfFrame, a started Coroutine...) wait one frame.
		/// </summary>
		public static IEnumerator Adapt(IEnumerator routine) => routine == null ? null : new UnityYields(routine);

		sealed class UnityYields(IEnumerator inner) : IEnumerator, IDisposable
		{
			public object Current { get; private set; }

			public bool MoveNext()
			{
				if (!inner.MoveNext()) return false;
				Current = Translate(inner.Current);
				return true;
			}

			public void Reset() => inner.Reset();

			public void Dispose() => (inner as IDisposable)?.Dispose();

			static object Translate(object y) => y switch
			{
				null => null,
				WaitForSeconds w => _waitForSecondsField != null ? (float)_waitForSecondsField.GetValue(w)! : null,
				AsyncOperation op => WaitWhileNotDone(op),
				UnityYields _ => y,
				ProgressReport _ => y,
				IEnumerator e => new UnityYields(e),
				_ => y is float or int or double ? y : null
			};

			static IEnumerator WaitWhileNotDone(AsyncOperation op)
			{
				while (!op.isDone) yield return null;
			}
		}
	}
}