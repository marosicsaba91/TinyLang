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
	/// Holds the waits that need ticks (Seconds, Frame, a polled 'wait until', C# coroutines), not the
	/// scripts: in Play mode a single hidden, DontDestroyOnLoad GameObject ticks them from Update with
	/// scaled Time.deltaTime; in Edit mode the editor does (Inspector runs). A script parked on an event
	/// costs nothing. It also tracks the runs started from Unity fields: a run whose owner is destroyed is
	/// stopped when one of its waits wants to go on; while the owner is a disabled Behaviour the run is
	/// held (its ticking waits get no time) and resumes when the owner is enabled again.
	/// </summary>
	[AddComponentMenu("")]
	public sealed partial class TinyRunner : MonoBehaviour
	{
		[NoAutoStaticsCleanup] static readonly TinyTicker _ticker = new();
		[AutoStaticsCleanup] static readonly HashSet<Execution> _runs = new();
		[AutoStaticsCleanup] static readonly Dictionary<Execution, UnityEngine.Object> _held = new();
		[AutoStaticsCleanup] static readonly List<KeyValuePair<Execution, UnityEngine.Object>> _resuming = new();
		[AutoStaticsCleanup] static TinyRunner _driver;

		/// <summary>The ticker of every run started from Unity, ticked with Unity's main loop.</summary>
		public static TinyTicker Ticker
		{
			get
			{
				EnsureDriver();
				return _ticker;
			}
		}

		/// <summary>The tracked runs that haven't ended.</summary>
		public static int ActiveCount => _runs.Count;

		static void EnsureDriver()
		{
			if (!Application.isPlaying || _driver != null) return;
			// Not DontSave: a DontSave object outlives Play mode, and every leftover driver would tick the waits again.
			GameObject go = new("TinyRunner") { hideFlags = HideFlags.HideInHierarchy | HideFlags.NotEditable };
			DontDestroyOnLoad(go);
			_driver = go.AddComponent<TinyRunner>();
		}

		/// <summary>Tracks a running run until it ends: its owner gates it (null: none), and <paramref name="onEnd"/> gets it when it ends.</summary>
		public static void Track(Execution run, UnityEngine.Object owner, Action<Execution> onEnd = null)
		{
			if (run.Status != ExecutionStatus.Running) return;
			EnsureDriver();
			run.Gate = ReferenceEquals(owner, null) ? null : () => Gate(run, owner);
			if (!_runs.Add(run)) return;
			void Ended(Execution e)
			{
				e.Ended -= Ended;
				_runs.Remove(e);
				_held.Remove(e);
				onEnd?.Invoke(e);
			}
			run.Ended += Ended;
		}

		public static bool IsTracked(Execution run) => _runs.Contains(run);

		static ResumeGate Gate(Execution run, UnityEngine.Object owner)
		{
			if (owner == null) return ResumeGate.Stop;
			if (owner is Behaviour b && !b.isActiveAndEnabled)
			{
				_held[run] = owner;
				return ResumeGate.Hold;
			}
			return ResumeGate.Go;
		}

		public static void StopAll()
		{
			foreach (Execution run in new List<Execution>(_runs)) run.Stop();
			_runs.Clear();
			_held.Clear();
		}

		/// <summary>One tick: the ticking waits get <paramref name="deltaTime"/>, then the held runs whose owner is back resume.</summary>
		public static void TickAll(float deltaTime)
		{
			_ticker.Tick(deltaTime);
			if (_held.Count == 0) return;
			_resuming.Clear();
			_resuming.AddRange(_held);
			foreach (KeyValuePair<Execution, UnityEngine.Object> h in _resuming)
			{
				if (h.Value != null && h.Value is Behaviour b && !b.isActiveAndEnabled) continue;
				_held.Remove(h.Key);
				h.Key.Advance();
			}
			_resuming.Clear();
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
namespace Tiny
{
	/// <summary>Unity's wait Seconds(t): ticked by <see cref="TinyRunner"/> with the main loop's scaled time.</summary>
	public sealed class UnitySecondsWait() : SecondsWait(0)
	{
		protected override TinyTicker Ticker => TinyRunner.Ticker;
	}

	/// <summary>wait Frame(): over at the next frame of <see cref="TinyRunner"/>.</summary>
	public sealed class FrameWait : NextTickWait
	{
		protected override TinyTicker Ticker => TinyRunner.Ticker;
	}
}
