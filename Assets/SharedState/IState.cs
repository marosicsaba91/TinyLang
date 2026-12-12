using Tiny;
using UnityEngine;

namespace SharedState;

public delegate void ValueChanged<in T>(T oldValue, T newValue);

/// <summary>A value shared between systems, with events when it changes (OnChanged, from IChanging: TinyLang scripts wait for it without ticking).</summary>
public interface IState<T> : IChanging
{
	T Value { get; }
	event ValueChanged<T> ValueChangedFromTo;
}

/// <summary>Setting Value fires the events only on a change; SetValueWithForcedInvoke always fires them.</summary>
public interface IStateSettable<T> : IState<T>
{
	new T Value { get; set; }
	void SetValueWithForcedInvoke(T value);
}

// One non-generic interface per type, for code and tools that can't name generic types.
public interface IBool : IStateSettable<bool> { }
public interface IInt : IStateSettable<int> { }
public interface IFloat : IStateSettable<float> { }
public interface IString : IStateSettable<string> { }
public interface IVector2 : IStateSettable<Vector2> { }
public interface IVector3 : IStateSettable<Vector3> { }
public interface IColor : IStateSettable<Color> { }
