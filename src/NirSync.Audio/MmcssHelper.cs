using System.Runtime.InteropServices;

namespace NirSync.Audio;

/// <summary>
/// Registers the current thread with the Windows Multimedia Class Scheduler Service (MMCSS)
/// under the "Pro Audio" task profile to minimize glitches under CPU load.
/// </summary>
internal static partial class MmcssHelper
{
    [DllImport("avrt.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr AvSetMmThreadCharacteristicsW(string taskName, out uint taskIndex);

    [DllImport("avrt.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AvRevertMmThreadCharacteristics(IntPtr avrtHandle);

    public static IDisposable EnterProAudio()
    {
        try
        {
            var handle = AvSetMmThreadCharacteristicsW("Pro Audio", out _);
            return handle == IntPtr.Zero ? NullScope.Instance : new Scope(handle);
        }
        catch
        {
            return NullScope.Instance;
        }
    }

    private sealed class Scope(IntPtr handle) : IDisposable
    {
        private IntPtr _handle = handle;
        public void Dispose()
        {
            var h = Interlocked.Exchange(ref _handle, IntPtr.Zero);
            if (h != IntPtr.Zero)
            {
                try { AvRevertMmThreadCharacteristics(h); } catch { }
            }
        }
    }

    private sealed class NullScope : IDisposable
    {
        public static readonly NullScope Instance = new();
        public void Dispose() { }
    }
}
