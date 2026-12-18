using System;
using System.Collections.Generic;

namespace SharedState;

/// <summary>The base of every state component (State&lt;T&gt;, the UI-control states), for their one Inspector.</summary>
public abstract class State : UnityEngine.MonoBehaviour, IBoxedState
{
	public bool debugLogChanged;

	public abstract object BoxedValue { get; set; }
	public abstract event Action OnChanged;
	public virtual string ToDisplayString() => BoxedValue?.ToString() ?? "";
}

/// <summary>A shared state on a GameObject. It starts at default(T): its owner sets the value. The live value shows in the Inspector.</summary>
public abstract class State<T> : State, IStateSettable<T>
{
	T _value;

	public event ValueChanged<T> ValueChangedFromTo;
	public override event Action OnChanged;

	public T Value
	{
		get => _value;
		set
		{
			if (!EqualityComparer<T>.Default.Equals(_value, value)) SetValueWithForcedInvoke(value);
		}
	}

	public override object BoxedValue
	{
		get => _value;
		set => Value = (T)value;
	}

	public void SetValueWithForcedInvoke(T value)
	{
		T oldValue = _value;
		_value = value;
		if (debugLogChanged) UnityEngine.Debug.Log($"{name} changed from {oldValue} to {_value}", this);
		ValueChangedFromTo?.Invoke(oldValue, _value);
		OnChanged?.Invoke();
	}
}
