using System.Runtime.InteropServices;

namespace Snapseek.Core.Indexing;

/// <summary>
/// Puts the current thread in Windows "background processing mode": low CPU, I/O and memory priority,
/// so indexing does not slow down the PC.
/// </summary>
internal static partial class BackgroundMode
{
    private const int ThreadModeBackgroundBegin = 0x00010000;
    private const int ThreadModeBackgroundEnd = 0x00020000;

    public static IDisposable Enter()
    {
        var entered = SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundBegin);
        return new Scope(entered);
    }

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GetCurrentThread();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetThreadPriority(IntPtr thread, int priority);

    private sealed class Scope(bool entered) : IDisposable
    {
        private bool _entered = entered;

        public void Dispose()
        {
            if (_entered)
            {
                _entered = false;
                SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundEnd);
            }
        }
    }
}
