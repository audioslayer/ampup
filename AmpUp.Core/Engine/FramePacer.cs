using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AmpUp.Core.Engine;

/// <summary>
/// Keeps a loop at a steady rate. Ordinary Windows waits are rounded up to 15.6 ms steps, which turned
/// "30 fps" into 21 and "60 fps" into 32; this uses a high-resolution timer where there is one.
/// </summary>
public sealed class FramePacer : IDisposable
{
    private sealed class TimerHandle : WaitHandle
    {
        public TimerHandle(IntPtr handle) => SafeWaitHandle = new SafeWaitHandle(handle, ownsHandle: true);
    }

    private readonly WaitHandle _cancel;
    private readonly TimerHandle? _timer;
    private readonly WaitHandle[]? _both;
    private long _due = Stopwatch.GetTimestamp();

    public FramePacer(WaitHandle cancel)
    {
        _cancel = cancel;
        if (!OperatingSystem.IsWindows()) return;
        IntPtr handle = CreateWaitableTimerExW(IntPtr.Zero, IntPtr.Zero, HighResolution, AllAccess);
        if (handle == IntPtr.Zero) return; // before Windows 10 1803
        _timer = new TimerHandle(handle);
        _both = new[] { _cancel, _timer };
    }

    /// <summary>Waits until the next frame is due, at least <paramref name="minRestMs"/>. True = cancelled.</summary>
    public bool WaitForNext(double periodMs, double minRestMs = 0)
    {
        long now = Stopwatch.GetTimestamp();
        long earliest = now + Ticks(Math.Max(minRestMs, 0));
        _due += Ticks(periodMs);
        // Behind: carry on from here instead of rushing frames to catch up. Far ahead: the rate was changed.
        if (_due < earliest) _due = earliest;
        else if (_due > now + Ticks(periodMs)) _due = Math.Max(earliest, now + Ticks(periodMs));

        double wait = (_due - now) * 1000.0 / Stopwatch.Frequency;
        if (wait < 0.2) return _cancel.WaitOne(0);
        if (_timer != null)
        {
            long relative = -(long)(wait * 10_000); // 100 ns units, negative = from now
            if (SetWaitableTimer(_timer.SafeWaitHandle, ref relative, 0, IntPtr.Zero, IntPtr.Zero, false))
                return WaitHandle.WaitAny(_both!, (int)wait + 100) == 0;
        }
        return _cancel.WaitOne(Math.Max(1, (int)wait));
    }

    private static long Ticks(double ms) => (long)(ms * Stopwatch.Frequency / 1000.0);

    public void Dispose() => _timer?.Dispose();

    private const uint HighResolution = 0x2, AllAccess = 0x1F0003;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, IntPtr name, uint flags, uint access);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long due, int period, IntPtr routine, IntPtr arg,
        [MarshalAs(UnmanagedType.Bool)] bool resume);
}
