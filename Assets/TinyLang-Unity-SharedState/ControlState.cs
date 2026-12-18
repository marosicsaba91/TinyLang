using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace SharedState;

/// <summary>
/// A UI control used as a state directly, with no state object in between: Value reads and sets the control, and the
/// events fire on every change of it, by the user or by code.
/// </summary>
public abstract class ControlState<TControl, T> : State, IStateSettable<T> where TControl : Selectable
{
	TControl _control;
	T _last;

	public event ValueChanged<T> ValueChangedFromTo;
	public override event Action OnChanged;

	protected TControl Control => _control ? _control : _control = GetComponent<TControl>();

	public T Value
	{
		get => Read(Control);
		set => Write(Control, value, true);
	}

	public override object BoxedValue
	{
		get => Value;
		set => Value = (T)value;
	}

	public void SetValueWithForcedInvoke(T value)
	{
		Write(Control, value, false);
		Notify(value);
	}

	protected abstract T Read(TControl control);
	/// <summary>Sets the control; with notify, through its own change event (which fires only on a change).</summary>
	protected abstract void Write(TControl control, T value, bool notify);
	protected abstract UnityEvent<T> Changed(TControl control);

	void Awake()
	{
		_last = Read(Control);
		Changed(Control).AddListener(Notify);
	}

	void Notify(T value)
	{
		T old = _last;
		_last = value;
		if (debugLogChanged) Debug.Log($"{name} changed from {old} to {value}", this);
		ValueChangedFromTo?.Invoke(old, value);
		OnChanged?.Invoke();
	}
}
