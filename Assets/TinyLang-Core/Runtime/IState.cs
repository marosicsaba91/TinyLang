namespace Tiny
{
    /// <summary>
    /// A value shared between systems: it can be read and set, and tells when it changes. A script links it as
    /// state&lt;T&gt; (link state&lt;bool&gt; open) and uses it like a T: if open, open = false, wait until change open.
    /// </summary>
    public interface IState<T> : IChanging
    {
        T Value { get; set; }
    }
}
