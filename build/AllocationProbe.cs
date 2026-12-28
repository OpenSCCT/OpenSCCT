using System;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace OpenScct.Testing;

/// <summary>Runs the complete allocation contract, including setup and warmup, away from runner execution context.</summary>
internal static class AllocationProbe
{
    public static void Run(Action test)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception error) { failure = ExceptionDispatchInfo.Capture(error); }
        });
        if (ExecutionContext.IsFlowSuppressed()) thread.Start();
        else
        {
            using (ExecutionContext.SuppressFlow()) thread.Start();
        }
        thread.Join();
        failure?.Throw();
    }

    /// <summary>
    /// The fewest bytes this thread allocated in one run of <paramref name="window"/>, over at most five runs.
    /// It stops at the first run within <paramref name="allowed"/>. The runtime now and then charges a one-off
    /// allocation to the measured thread, for example when it recompiles hot code. Code that allocates in its
    /// steady state does so in every run.
    /// </summary>
    public static long Least(Action window, long allowed = 0)
    {
        long least = long.MaxValue;
        for (int run = 0; run < 5 && least > allowed; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            window();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            least = Math.Min(least, bytes);
        }
        return least;
    }

    /// <summary>As the other form, for a window that measures only part of its work and returns those bytes.</summary>
    public static long Least(Func<long> window)
    {
        long least = long.MaxValue;
        for (int run = 0; run < 5 && least > 0; run++)
        {
            long bytes = window();
            least = Math.Min(least, bytes);
        }
        return least;
    }
}
