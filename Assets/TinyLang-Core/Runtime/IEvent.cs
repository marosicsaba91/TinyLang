using System;

namespace Tiny
{
    /// <summary>
    /// A shared signal without a value: anyone can raise it, and listeners hear each raise. Every language knows it:
    /// link IEvent start, then start.Raise() raises it and wait Raised(start) waits for its next raise.
    /// </summary>
    public interface IEvent
    {
        event Action Raised;
        void Raise();
        /// <summary>The time of the last Raise, -1 before the first.</summary>
        float LastRaisedTime { get; }
    }
}
