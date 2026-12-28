using System;

namespace OpenScct.Net.Moves;

/// <summary>
/// How late a client's newest input reaches the server: the server's tick less the input's tick, for the last
/// <see cref="Window"/> batches. The two clocks start apart, so only differences between the values mean anything.
/// </summary>
public sealed class InputArrivals
{
    public const int Window = 128;

    /// <summary>The batches <see cref="SoonestRecent"/> looks at.</summary>
    public const int Recent = 8;

    /// <summary>Lateness past the soonest arrival that is still told apart.</summary>
    private const int Spread = 32;

    private readonly long[] _late = new long[Window];
    private int _next;

    public int Count { get; private set; }

    public void Clear() { Count = 0; _next = 0; }

    public void Add(long late)
    {
        _late[_next] = late;
        _next = (_next + 1) % Window;
        Count = Math.Min(Count + 1, Window);
    }

    /// <summary>The least late of the last <see cref="Recent"/> batches.</summary>
    public long SoonestRecent
    {
        get
        {
            long soonest = long.MaxValue;
            for (int i = 1; i <= Math.Min(Recent, Count); i++) soonest = Math.Min(soonest, _late[(_next - i + Window) % Window]);
            return soonest;
        }
    }

    /// <summary>The lateness 19 in 20 batches stay within.</summary>
    public long NearlyAll => Percentile(95);

    /// <summary>The lateness half the batches stay within.</summary>
    public long Typical => Percentile(50);

    private long Percentile(int percent)
    {
        if (Count == 0) return 0;
        long soonest = long.MaxValue;
        for (int i = 0; i < Count; i++) soonest = Math.Min(soonest, _late[i]);
        Span<int> histogram = stackalloc int[Spread + 1];
        histogram.Clear();
        for (int i = 0; i < Count; i++) histogram[(int)Math.Min(Spread, _late[i] - soonest)]++;
        int rank = (Count * percent + 99) / 100;
        for (int i = 0; i <= Spread; i++)
        {
            rank -= histogram[i];
            if (rank <= 0) return soonest + i;
        }

        return soonest + Spread;
    }
}
