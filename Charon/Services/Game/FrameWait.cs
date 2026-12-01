using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Charon.Services.Game;

/// <summary>
/// Waits until a <see cref="Stopwatch"/> time on Windows' high-resolution timer. Thread.Sleep can be
/// off by up to 15 ms (a whole 60 fps frame) unless something has raised the system timer, and the
/// usual cure, spinning for the last stretch, burns the CPU time a frame limit is there to save.
/// </summary>
public sealed class FrameWait : IDisposable
{
    private const uint HighResolution = 0x2; // CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, Windows 10 1803 and later
    private const uint AllAccess = 0x1F0003;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(nint timer, in long dueTime, int period, nint completion, nint argument,
        [MarshalAs(UnmanagedType.Bool)] bool resume);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(nint handle, uint milliseconds);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    private nint _timer = CreateWaitableTimerExW(0, null, HighResolution, AllAccess);

    /// <summary>The high-resolution timer is in use; otherwise waits fall back to Thread.Sleep.</summary>
    public bool Precise => _timer != 0;

    public void Until(long stopwatchTime)
    {
        var left = stopwatchTime - Stopwatch.GetTimestamp();
        if (left <= 0)
            return;

        var hundredNanoseconds = (long)(left * (10_000_000.0 / Stopwatch.Frequency));
        var due = -hundredNanoseconds; // negative = from now
        if (_timer != 0 && SetWaitableTimer(_timer, in due, 0, 0, 0, false))
            WaitForSingleObject(_timer, (uint)(hundredNanoseconds / 10_000 + 50)); // never stuck on it
        else
            Thread.Sleep((int)(hundredNanoseconds / 10_000));
    }

    public void Dispose()
    {
        if (_timer != 0)
            CloseHandle(_timer);
        _timer = 0;
    }
}
