using System;

namespace SharedState;

/// <summary>A shared signal without a value: anyone can raise it, and listeners hear each raise.</summary>
public interface IEvent
{
	event Action Raised;
	void Raise();
	/// <summary>Time.time of the last Raise, -1 before the first.</summary>
	float LastRaisedTime { get; }
}
