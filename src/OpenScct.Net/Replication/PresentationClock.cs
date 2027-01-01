using System;
using OpenScct.Core;

namespace OpenScct.Net;

/// <summary>A monotonic playout clock. Buffer changes adjust speed, never rewind displayed time.</summary>
public sealed class PresentationClock
{
    /// <summary>The longest delay, in ticks. The server's lag compensation allows for it.</summary>
    public const int MaxDelayTicks = 10;

    private const int MinDelayTicks = 2;
    private const int Window = 120;

    /// <summary>So many packets in a row outside the usual spread mean that the link or a clock has changed for good.</summary>
    private const int ShiftPackets = 6;

    /// <summary>The delay changes by one tick in this many, as fast as displayed time can follow.</summary>
    private const int DelayStepTicks = 8;

    private const long ResyncDistance = 8 * NetTimeline.Fraction;
    private const long AheadDistance = 2 * NetTimeline.Fraction;

    // Server tick minus local tick at each packet's arrival. A late packet has a smaller one.
    private readonly int[] _arrivals = new int[Window];
    private readonly int[] _sorted = new int[Window];
    private int _next;
    private int _count;
    private int _earliest;
    private int _latest;
    private int _unusual;
    private long _lastServer = -1;
    private long _time = -1;
    private long _lastAdvance = -1;
    private long _delayChanged;

    public long TimeFixed => _time;
    public int DelayTicks { get; private set; } = MinDelayTicks;
    public long Underflows { get; private set; }

    /// <summary>Ticks in which displayed time waited for a silent server.</summary>
    public long Held { get; private set; }

    public void Observe(long serverTick, long localTick)
    {
        if (serverTick <= _lastServer) return;
        _lastServer = serverTick;
        int arrival = (int)(serverTick - localTick);
        _unusual = _count > 0 && (arrival > _earliest || arrival < _latest) ? _unusual + 1 : 0;
        _arrivals[_next] = arrival;
        _next = (_next + 1) % Window;
        _count = Math.Min(_count + 1, Window);
        if (_unusual >= ShiftPackets)
        {
            _count = ShiftPackets;
            _unusual = 0;
        }

        MeasureSpread();
    }

    /// <summary>The usual earliest and latest arrival. One packet in twenty at either end is an exception and does not count.</summary>
    private void MeasureSpread()
    {
        for (int i = 0; i < _count; i++) _sorted[i] = _arrivals[(_next - 1 - i + Window) % Window];
        Array.Sort(_sorted, 0, _count);
        int exceptions = _count / 20;
        _latest = _sorted[exceptions];
        _earliest = _sorted[_count - 1 - exceptions];
    }

    /// <summary>Moves the delay a tick towards what the link needs. A jump would stop displayed time or skip part of it.</summary>
    private void AdjustDelay(long localTick, int minimumDelayTicks)
    {
        int wanted = Math.Clamp(Math.Clamp(minimumDelayTicks, MinDelayTicks, 6) + _earliest - _latest, MinDelayTicks, MaxDelayTicks);
        if (_lastAdvance < 0)
        {
            DelayTicks = wanted;
        }
        else if (wanted != DelayTicks && localTick - _delayChanged >= DelayStepTicks)
        {
            DelayTicks += Math.Sign(wanted - DelayTicks);
            _delayChanged = localTick;
        }
    }

    public long Advance(long localTick, NetTimeline timeline, int minimumDelayTicks, int maxExtrapolationTicks = 6)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        if (!timeline.IsValid) return _time;
        AdjustDelay(localTick, minimumDelayTicks);
        long desired = timeline.RenderTimeFixed(localTick, DelayTicks);
        if (_lastAdvance < 0)
        {
            _time = desired;
        }
        else if (localTick > _lastAdvance)
        {
            long step = (localTick - _lastAdvance) * NetTimeline.Fraction;
            long error = desired - (_time + step);
            // Scene loading can stop client ticks while the server keeps running. Slewing a seconds-long gap
            // at 1/8 tick per tick would show stale poses and interaction targets for eight times that pause.
            // Recover forward discontinuities immediately; ordinary jitter still slews and time never rewinds.
            // The other way (the server stalled or runs slow) displayed time is ahead of the data: nothing new can
            // be shown, so it waits for the server instead of running on at 7/8 speed for seconds.
            long slowest = error < -AheadDistance ? -step : -step / 8;
            long next = error > ResyncDistance ? desired : _time + step + Math.Clamp(error, slowest, step / 8);
            // While the server is silent nothing is drawn past the extrapolation limit. Time that ran on regardless
            // would have to stand still afterwards for as long as the silence lasted.
            if (_lastServer >= 0)
            {
                long limit = (_lastServer + maxExtrapolationTicks) * NetTimeline.Fraction;
                if (next > limit)
                {
                    next = limit;
                    Held++;
                }
            }

            _time = Math.Max(_time, next);
        }

        _lastAdvance = localTick;
        if (_lastServer >= 0 && _time > _lastServer * NetTimeline.Fraction) Underflows++;
        return _time;
    }

    public float DelayMs => DelayTicks * Sim.DeltaTime * 1000f;
}
