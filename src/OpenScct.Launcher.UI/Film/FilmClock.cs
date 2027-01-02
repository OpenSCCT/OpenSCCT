using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace OpenScct.Launcher.UI.Film;

/// <summary>
/// Waits to within about a millisecond. A plain sleep on Windows is up to 16 ms late, which is half a frame, so there it
/// uses a high-resolution timer (Windows 10 1803 and later).
/// </summary>
internal sealed partial class FilmClock : IDisposable
{
    private const uint HighResolution = 2, AllAccess = 0x1F0003, Infinite = 0xFFFFFFFF;

    private nint _timer = OperatingSystem.IsWindows() ? CreateWaitableTimerExW(0, 0, HighResolution, AllAccess) : 0;

    /// <summary>Returns at the given <see cref="Stopwatch"/> time, or at once when it has passed.</summary>
    public void WaitUntil(long timestamp)
    {
        double seconds = (timestamp - Stopwatch.GetTimestamp()) / (double)Stopwatch.Frequency;
        if (seconds <= 0) return;
        // Negative: from now, in steps of 100 ns.
        long wait = -(long)(seconds * 1e7);
        if (_timer != 0 && SetWaitableTimer(_timer, in wait, 0, 0, 0, 0) != 0) _ = WaitForSingleObject(_timer, Infinite);
        else Thread.Sleep(TimeSpan.FromSeconds(seconds));
    }

    public void Dispose()
    {
        if (_timer != 0) _ = CloseHandle(_timer);
        _timer = 0;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);

    [LibraryImport("kernel32.dll")]
    private static partial int SetWaitableTimer(nint timer, in long due, int period, nint completion, nint argument, int resume);

    [LibraryImport("kernel32.dll")]
    private static partial uint WaitForSingleObject(nint handle, uint milliseconds);

    [LibraryImport("kernel32.dll")]
    private static partial int CloseHandle(nint handle);
}
