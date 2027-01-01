using System;

namespace OpenScct.Net;

/// <summary>Counters and link estimates for one connection.</summary>
public sealed class NetStats
{
    public long InBytes { get; internal set; }

    public long OutBytes { get; internal set; }

    public long InPackets { get; internal set; }

    public long OutPackets { get; internal set; }

    /// <summary>Gaps in the sequence numbers received (packets the other side sent that never arrived).</summary>
    public long InPacketsLost { get; internal set; }

    /// <summary>Packets dropped on arrival because a newer one had already been processed (late or duplicated).</summary>
    public long InPacketsOld { get; internal set; }

    public long InMalformed { get; internal set; }

    /// <summary>Packets dropped because they carried another connection's salt (spoofed, or late from an earlier connection).</summary>
    public long InWrongSalt { get; internal set; }

    /// <summary>Packets we sent that the other side reported missing (or that timed out).</summary>
    public long OutPacketsLost { get; internal set; }

    public long InBunches { get; internal set; }

    public long OutBunches { get; internal set; }

    public long OutReliableResends { get; internal set; }

    /// <summary>Reliable bunches sent again because no acknowledgement came in time (nothing had reported them lost).</summary>
    public long OutTimeoutResends { get; internal set; }

    /// <summary>Packets taken for lost whose acknowledgement came after all (they were reordered on the way).</summary>
    public long OutSpuriousLosses { get; internal set; }
    /// <summary>Early copies of small reliable bunches (<see cref="NetConnection.RepeatReliable"/>).</summary>
    public long OutReliableRepeats { get; internal set; }

    public long OutRepeatBytes { get; internal set; }

    /// <summary>True once a round trip sample has arrived.</summary>
    public bool HasRtt { get; private set; }

    /// <summary>Smoothed round trip time in microseconds (EWMA, 1/8 weight).</summary>
    public long RttMicros { get; private set; }

    /// <summary>Smoothed absolute change between consecutive round trip samples, in microseconds.</summary>
    public long JitterMicros { get; private set; }

    /// <summary>Last raw round trip sample in microseconds.</summary>
    public long LastRttMicros { get; private set; }

    /// <summary>
    /// Lowest round trip of the last <see cref="MinimumWindowSeconds"/> seconds. It is windowed so a route that got
    /// longer becomes the new normal, instead of looking like a queue for the rest of the connection.
    /// </summary>
    public long MinimumRttMicros { get; private set; }

    public const int MinimumWindowSeconds = 10;

    private readonly long[] _minimums = new long[MinimumWindowSeconds];
    private long _minimumSecond = -1;

    internal void AddRttSample(long micros, long now)
    {
        if (!HasRtt)
        {
            HasRtt = true;
            RttMicros = micros;
            JitterMicros = 0;
        }
        else
        {
            long delta = micros - LastRttMicros;
            if (delta < 0)
            {
                delta = -delta;
            }

            RttMicros += (micros - RttMicros) / 8;
            JitterMicros += (delta - JitterMicros) / 8;
        }

        LastRttMicros = micros;
        AddMinimum(micros, now / 1_000_000);
    }

    /// <summary>Forgets the older minimum: the round trip as it is now is the new base.</summary>
    internal void RestartMinimum(long micros)
    {
        Array.Fill(_minimums, long.MaxValue);
        if (_minimumSecond >= 0)
        {
            _minimums[(int)(_minimumSecond % MinimumWindowSeconds)] = micros;
        }

        MinimumRttMicros = micros;
    }

    private void AddMinimum(long micros, long second)
    {
        if (_minimumSecond < 0 || second - _minimumSecond >= MinimumWindowSeconds || second < _minimumSecond)
        {
            Array.Fill(_minimums, long.MaxValue);
        }
        else
        {
            for (long s = _minimumSecond + 1; s <= second; s++)
            {
                _minimums[(int)(s % MinimumWindowSeconds)] = long.MaxValue;
            }
        }

        _minimumSecond = second;
        ref long slot = ref _minimums[(int)(second % MinimumWindowSeconds)];
        slot = Math.Min(slot, micros);
        long minimum = long.MaxValue;
        foreach (long m in _minimums)
        {
            minimum = Math.Min(minimum, m);
        }

        MinimumRttMicros = minimum;
    }
}
