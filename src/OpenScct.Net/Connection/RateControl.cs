using System;
using OpenScct.Provenance;

namespace OpenScct.Net;

/// <summary>
/// The send rate of one connection from what its link shows (<see cref="RateControlMode.Congestion"/>, an OpenSCCT
/// addition; spec/net/modern-synchronization.md, "Send rate and shares"). Several times a second it looks at two signs:
/// a queue (the round trip stays above its lowest of the last ten seconds) and loss well above what a wireless link
/// loses by itself. Either one sets the rate a little below what the link was seen to deliver. Without them the rate
/// climbs back, quickly up to where trouble began and carefully past it.
/// <para>A peer that says nothing at all (a frozen game, a pulled cable) proves neither: its silence and the burst of
/// late acknowledgements after it are ignored. When slowing down does not make a sign go away, its cause is not this
/// connection, so the sign becomes the new normal and the rate comes back.</para>
/// </summary>
public sealed class RateControl
{
    [Provenance(ProvenanceKind.Estimated, "Several decisions within a second, each over a dozen packets at 60 Hz")]
    private const long Interval = 200_000;

    [Provenance(ProvenanceKind.Estimated, "More than frame timing adds to the best of a dozen round trips")]
    private const long QueueDelay = 40_000;

    [Provenance(ProvenanceKind.Estimated, "Well above the 1 to 5 % a poor home link loses by itself")]
    private const float LossLimit = 0.1f;

    /// <summary>
    /// Packets the smoothed loss looks back over: about four seconds at 60 Hz. Over fewer, chance alone takes a link
    /// that loses 5 % past the limit now and then.
    /// </summary>
    private const float LossMemory = 240f;

    /// <summary>A peer silent for this long is not reporting on the link.</summary>
    internal const long Silence = 200_000;

    [Provenance(ProvenanceKind.Estimated, "Doubles the rate in one second")]
    private const float FastGrowth = 1.15f;

    [Provenance(ProvenanceKind.Estimated, "About 10 % a second beside the rate that last caused trouble")]
    private const float CarefulGrowth = 1.02f;

    /// <summary>How long the rate that caused trouble is remembered.</summary>
    private const long CarefulFor = 5_000_000;

    private long _lastUpdate = -1;
    private long _acked;
    private int _ackedPackets;
    private int _lostPackets;
    private long _sent;
    private long _bestRtt = long.MaxValue;
    private long _delivery;
    private long _previousDelivery;
    private float _loss;
    private float _usualLoss;
    private int _queued;
    private long _ignoreUntil;
    private long _nextCut;
    private long _troubleRate;
    private long _troubleTime = long.MinValue / 2;

    // The run of cuts under way: what the rate and the sign were when it began.
    private int _cuts;
    private long _rateBeforeCuts;
    private long _queueBeforeCut;
    private float _lossBeforeCut;
    private int _uselessCuts;
    private bool _cutForLoss;
    private long _countFrom;
    private int _lostSinceCut;
    private int _packetsSinceCut;

    public RateControl(int minimum, int maximum, int start)
    {
        Minimum = Math.Min(minimum, maximum);
        Maximum = maximum;
        Rate = Math.Clamp(start, Minimum, Maximum);
    }

    public int Minimum { get; }

    public int Maximum { get; private set; }

    /// <summary>Moves the ceiling. The rate climbs to a higher one as the link allows and drops to a lower one at once.</summary>
    internal void SetMaximum(int maximum)
    {
        Maximum = Math.Max(Minimum, maximum);
        Rate = Math.Min(Rate, Maximum);
    }

    /// <summary>Bytes per second, UDP and IP headers included.</summary>
    public int Rate { get; private set; }

    /// <summary>Bytes per second the other side acknowledged lately.</summary>
    public long DeliveryRate => Math.Max(_delivery, _previousDelivery);

    /// <summary>Bytes per second sent lately.</summary>
    public long UsedRate { get; private set; }

    /// <summary>Share of packets lost, smoothed (0 to 1).</summary>
    public float Loss => _loss;

    /// <summary>Times the rate was cut.</summary>
    public long Cuts { get; private set; }

    /// <summary>When the rate was last cut, host microseconds.</summary>
    public long LastCutTime { get; private set; } = long.MinValue / 2;

    internal void OnSent(int bytes) => _sent += bytes;

    internal void OnAcked(int bytes)
    {
        _acked += bytes;
        _ackedPackets++;
    }

    internal void OnLost() => _lostPackets++;

    /// <summary>A packet taken for lost had only been overtaken.</summary>
    internal void OnSpuriousLoss(int bytes)
    {
        _acked += bytes;
        _lostPackets--;
    }

    /// <summary>Packets counted as lost that arrived after all, too late for what they carried.</summary>
    internal void OnArrivedLate(int packets) => _lostPackets -= packets;

    internal void OnRtt(long micros) => _bestRtt = Math.Min(_bestRtt, micros);

    /// <summary>The peer is back after <paramref name="silence"/>: what its first acknowledgements say is about the pause.</summary>
    internal void OnPeerReturned(long silence, long now, long rtt)
    {
        if (silence > Silence)
        {
            _ignoreUntil = now + rtt + Interval;
        }
    }

    /// <summary>Call every frame. <paramref name="lastReceive"/> is when the peer last sent anything.</summary>
    internal void Update(long now, long lastReceive, NetStats stats)
    {
        if (_lastUpdate < 0)
        {
            _lastUpdate = now;
            return;
        }

        long elapsed = now - _lastUpdate;
        if (elapsed < Interval)
        {
            return;
        }

        _lastUpdate = now;
        UsedRate = _sent * 1_000_000 / elapsed;
        bool informed = now - lastReceive <= Silence && now >= _ignoreUntil && elapsed < 1_000_000;
        int packets = Math.Max(0, _ackedPackets + _lostPackets);
        if (informed && packets > 0)
        {
            _previousDelivery = _delivery;
            _delivery = _acked * 1_000_000 / elapsed;
            // Below zero when packets counted as lost in the last interval turned up in this one.
            float loss = Math.Clamp(_lostPackets / (float)packets, -1f, 1f);
            _loss = Math.Max(0f, _loss + (loss - _loss) * (packets / (packets + LossMemory)));
            if (now - elapsed >= _countFrom)
            {
                _lostSinceCut += _lostPackets;
                _packetsSinceCut += packets;
            }

            long queue = _bestRtt == long.MaxValue || !stats.HasRtt ? 0 : Math.Max(0, _bestRtt - stats.MinimumRttMicros);
            Decide(now, queue, stats);
        }

        _sent = 0;
        _acked = 0;
        _ackedPackets = 0;
        _lostPackets = 0;
        _bestRtt = long.MaxValue;
    }

    private void Decide(long now, long queue, NetStats stats)
    {
        // On a link whose round trips vary by themselves even the best of an interval varies, so it takes more there.
        // One slow interval is a hiccup of the radio or of a frame; a queue is still there in the next one.
        _queued = queue > QueueDelay + stats.JitterMicros ? _queued + 1 : 0;
        if (now < _nextCut)
        {
            return;
        }

        if (_cutForLoss)
        {
            // Judge the last cut by the packets sent since, not by the loss that led to it.
            _loss = Math.Max(0, _lostSinceCut) / (float)Math.Max(1, _packetsSinceCut);
        }

        bool lossy = _loss > _usualLoss + LossLimit;
        if (_queued < 2 && !lossy)
        {
            _cuts = 0;
            _uselessCuts = 0;
            _cutForLoss = false;
            _usualLoss = Math.Min(_usualLoss, _loss);
            bool careful = now - _troubleTime < CarefulFor && Rate >= _troubleRate * 9 / 10;
            Rate = Math.Min(Maximum, (int)(Rate * (careful ? CarefulGrowth : FastGrowth)) + 1);
            return;
        }

        if (_cuts > 0 && (_cutForLoss ? _loss > _lossBeforeCut * 0.7f : queue > _queueBeforeCut * 7 / 10))
        {
            _uselessCuts++;
        }

        if (_uselessCuts >= 2)
        {
            // Two cuts changed nothing: somebody else fills the queue, the route got longer or the link just loses this much.
            if (lossy)
            {
                _usualLoss = _loss;
            }

            if (_queued >= 2)
            {
                stats.RestartMinimum(_bestRtt);
            }

            Rate = (int)Math.Clamp(_rateBeforeCuts, Minimum, Maximum);
            _troubleTime = long.MinValue / 2;
            _cuts = 0;
            _uselessCuts = 0;
            _queued = 0;
            _cutForLoss = false;
            return;
        }

        // What a full link delivers is what it can carry. Stay below that by as much as empties the queue in about a second.
        float keep = Math.Clamp(1f - queue / 1_000_000f, 0.5f, 0.85f);
        long carried = _cuts == 0 ? Math.Min(Rate, Math.Max(DeliveryRate, Minimum)) : Rate;
        if (_cuts == 0)
        {
            _rateBeforeCuts = carried;
            _troubleRate = carried;
        }

        _troubleTime = now;
        _cuts++;
        Cuts++;
        LastCutTime = now;
        _queueBeforeCut = queue;
        _lossBeforeCut = _loss;
        _cutForLoss = lossy;
        Rate = (int)Math.Clamp((long)(carried * keep), Minimum, Maximum);
        long settle = lossy ? 1_000_000 : Math.Max(2 * Interval, (long)(queue / (1f - keep)));
        _nextCut = now + stats.RttMicros + settle;
        _countFrom = now + stats.RttMicros;
        _lostSinceCut = 0;
        _packetsSinceCut = 0;
    }
}
