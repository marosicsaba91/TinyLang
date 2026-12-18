using Tiny;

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

/// <summary>Any bool, int or float state read as a float: true is 1, false 0. OnChanged fires with the state's.</summary>
public interface INumber : IChanging
{
	float FloatValue { get; }
}

// One non-generic interface per type, for code and tools that can't name generic types. The Unity types' are in Tiny.Unity.SharedState.
public interface IBool : IStateSettable<bool>, INumber
{
	float INumber.FloatValue => Value ? 1 : 0;
}

public interface IInt : IStateSettable<int>, INumber
{
	float INumber.FloatValue => Value;
}

public interface IFloat : IStateSettable<float>, INumber
{
	float INumber.FloatValue => Value;
}

public interface IString : IStateSettable<string> { }
