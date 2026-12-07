using System.Collections;
using System.Collections.Generic;
using System.Linq;
using SharedState;
using UnityEngine;

namespace Tiny.Samples;

/// <summary>
/// The TinyLang bridge to the shared states: [Ref] IFloatState speed, then speed.Value to read and set (events fire only
/// on a change), speed.ForceSet(x) to always fire them and WaitForChange(speed) to wait for the next change.
/// WaitForAnyChange(states) waits for the next change of any state of a List or Set.
/// The shared events: [Ref] IEvent start, then WaitFor(start) to wait for the next raise and start.Raise() to raise it.
/// </summary>
public static class SharedStateLibrary
{
	/// <summary>Events, and bool, int, float, string, Vector2, Vector3 and Color states. Call AddVectors and AddColor first.</summary>
	public static TinyLangBuilder Add(TinyLangBuilder b)
	{
		AddEvent(b);
		AddState<IBoolState, bool>(b);
		AddState<IIntState, int>(b);
		AddState<IFloatState, float>(b);
		AddState<IStringState, string>(b);
		AddState<IVector2State, Vector2>(b);
		AddState<IVector3State, Vector3>(b);
		AddState<IColorState, Color>(b);
		return b;
	}

	/// <summary>One more state type, for example an enum's: b.AddEnum&lt;MyEnum&gt;(), then AddState&lt;IMyEnumState, MyEnum&gt;(b).</summary>
	public static TinyLangBuilder AddState<TState, T>(TinyLangBuilder b) where TState : class, IStateSettable<T>
	{
		b.AddInterface<TState>();
		b.AddProperty("Value", (TState s) => s.Value, (TState s, T v) => s.Value = v);
		b.AddMethod("ForceSet", (TState s, T v) => s.SetValueWithForcedInvoke(v));
		b.AddCoroutine("WaitForChange", (TState s) => WaitForChange(s));
		b.AddCoroutine("WaitForAnyChange", (List<TState> states) => WaitForAnyChange<T>(states));
		b.AddCoroutine("WaitForAnyChange", (HashSet<TState> states) => WaitForAnyChange<T>(states));
		return b;
	}

	/// <summary>The IEvent type with Raise() and WaitFor(e).</summary>
	public static TinyLangBuilder AddEvent(TinyLangBuilder b)
	{
		b.AddInterface<IEvent>();
		b.AddMethod("Raise", (IEvent e) => e.Raise());
		b.AddCoroutine("WaitFor", (IEvent e) => WaitFor(e));
		return b;
	}

	static IEnumerator WaitFor(IEvent e)
	{
		bool raised = false;
		void OnRaised() => raised = true;
		e.Raised += OnRaised;
		try
		{
			while (!raised) yield return null;
		}
		finally
		{
			e.Raised -= OnRaised;
		}
	}

	static IEnumerator WaitForChange<T>(IState<T> state)
	{
		bool changed = false;
		void OnChanged() => changed = true;
		state.Changed += OnChanged;
		try
		{
			while (!changed) yield return null;
		}
		finally
		{
			state.Changed -= OnChanged;
		}
	}

	static IEnumerator WaitForAnyChange<T>(IEnumerable<IState<T>> states)
	{
		bool changed = false;
		void OnChanged() => changed = true;
		List<IState<T>> watched = new(states.Where(s => s != null));
		foreach (IState<T> state in watched) state.Changed += OnChanged;
		try
		{
			while (!changed) yield return null;
		}
		finally
		{
			foreach (IState<T> state in watched) state.Changed -= OnChanged;
		}
	}
}
