using System;

namespace Tiny
{
    /// <summary>
    /// An object that tells when it changes. Scripts wait for it without ticking: 'wait until change x'
    /// resumes on its next change, and 'wait until' checks its condition again only when one of its
    /// IChanging objects (or script variables) changes. The script resumes inside the OnChanged call.
    /// </summary>
    public interface IChanging
    {
        event Action OnChanged;
    }
}
