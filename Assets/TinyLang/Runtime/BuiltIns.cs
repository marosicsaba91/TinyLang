using Tiny.Compiler;

namespace Tiny.Runtime
{
    /// <summary>
    /// Implementations of the task intrinsics (Stop, IsRunning, Progress). Used for a function that has no HostData of its own.
    /// Waits are not here: they need the coroutine runner.
    /// </summary>
    static class BuiltIns
    {
        public static bool TryInvoke(FunctionSymbol fn, object[] a, out object result)
        {
            result = null;
            if (!fn.IsIntrinsic) return false;
            switch (fn.Name)
            {
                case "Stop":
                    foreach (object t in a) (t as TaskHandle)?.Stop();
                    return true;
                case "IsRunning":
                    result = a[0] is TaskHandle running && running.IsRunning;
                    return true;
                case "Progress":
                    result = a[0] is TaskHandle p ? p.Progress : 1f;
                    return true;
            }
            return false;
        }
    }
}
