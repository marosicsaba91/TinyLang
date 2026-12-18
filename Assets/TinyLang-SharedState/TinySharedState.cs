using System;
using System.Collections.Generic;
using System.Linq;
using Tiny;
using Tiny.Runtime;

namespace SharedState;

/// <summary>
/// The TinyLang bridge to the shared states, opt-in: a language calls TinySharedState.Add(b) in its Define.
/// Link IFloat speed, then speed.Value to read and set (events fire only on a change), speed.ForceSet(x) to always
/// fire them. A state converts to its value by itself (wait until inMarker, float s = speed, speed * 2) and assigning
/// a value sets it (speed = 3, cube = false, turned += 90), and is IChanging: wait until change speed or
/// wait Changed(speed) waits for its next change, and 'wait until' re-checks only when it changes.
/// wait Changed(states) waits for the next change of any state of a List or Set.
/// INumber reads any bool, int or float state as a float (true is 1): link INumber hp, then float h = hp, wait Changed(hp).
/// The shared events: link IEvent start, then wait Raised(start) to wait for the next raise and start.Raise() to raise it.
/// Every wait here resumes the script at once, inside the change or the raise.
/// </summary>
public static class TinySharedState
{
	/// <summary>Events, and the bool, int, float and string states. TinySharedState_Unity.Add adds the Vector2, Vector3 and Color states.</summary>
	public static void Add(TinyLangBuilder b)
	{
		b.AddInterface<IEvent>();
		b.AddMethod("Raise", (IEvent e) => e.Raise());
		b.AddWait("Raised", (IEvent e) => new RaiseWait(e ?? throw new ArgumentNullException(nameof(e), "no event")));
		AddState<IBool, bool>(b);
		AddState<IInt, int>(b);
		AddState<IFloat, float>(b);
		AddState<IString, string>(b);
		b.AddInterface<INumber>();
		b.AddValue((INumber n) => n.FloatValue);
		AddChanged<INumber>(b);
	}

	/// <summary>One more state type, for example an enum's: b.AddEnum&lt;MyEnum&gt;(), then AddState&lt;IMyEnumState, MyEnum&gt;(b).</summary>
	public static void AddState<TState, T>(TinyLangBuilder b) where TState : class, IStateSettable<T>
	{
		b.AddInterface<TState>();
		b.AddValue((TState s) => s.Value, (s, v) => s.Value = v);
		b.AddMethod("ForceSet", (TState s, T v) => s.SetValueWithForcedInvoke(v));
		AddChanged<TState>(b);
	}

	static void AddChanged<TState>(TinyLangBuilder b) where TState : class, IChanging
	{
		b.AddWait("Changed", (TState s) => new ChangeWait([s ?? throw new ArgumentNullException(nameof(s), "no state")]));
		b.AddWait("Changed", (List<TState> states) => new ChangeWait([.. states.Where(x => x != null)]));
		b.AddWait("Changed", (HashSet<TState> states) => new ChangeWait([.. states.Where(x => x != null)]));
	}

	/// <summary>Over at the next change of any of its states.</summary>
	sealed class ChangeWait(IChanging[] states) : TinyWait
	{
		protected override void Begin()
		{
			foreach (IChanging s in states)
				s.OnChanged += Complete;
		}

		protected override void End()
		{
			foreach (IChanging s in states)
				s.OnChanged -= Complete;
		}
	}

	/// <summary>Over at the event's next raise.</summary>
	sealed class RaiseWait(IEvent e) : TinyWait
	{
		protected override void Begin() => e.Raised += Complete;
		protected override void End() => e.Raised -= Complete;
	}
}
