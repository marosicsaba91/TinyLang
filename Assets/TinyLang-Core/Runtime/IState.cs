namespace Tiny
{
    /// <summary>
    /// A value shared between systems that can be read, and tells when it changes. A script links it as state&lt;T&gt;
    /// (link state&lt;bool&gt; open) and uses it like a T: if open, wait until change open.
    /// </summary>
    public interface IGetState<out T> : IChanging
    {
        T Value { get; }
    }

    /// <summary>A shared value that can be set. A script sets a state&lt;T&gt; by assigning to it: open = true.</summary>
    public interface ISetState<in T>
    {
        T Value { set; }
    }

    /// <summary>
    /// A shared value that can be read and set. A script that only reads a state&lt;T&gt; takes any IGetState&lt;T&gt;, one
    /// that only sets it any ISetState&lt;T&gt;; one that does both needs an IState&lt;T&gt;.
    /// </summary>
    public interface IState<T> : IGetState<T>, ISetState<T>
    {
        new T Value { get; set; }

        T IGetState<T>.Value => Value;

        T ISetState<T>.Value
        {
            set => Value = value;
        }
    }
}
