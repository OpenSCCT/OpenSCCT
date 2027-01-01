using System;
using OpenScct.Core;
using OpenScct.Net;
using OpenScct.Provenance;

namespace OpenScct.Server;

/// <summary>
/// Whether one client's view times fit its link (spec/net/lag-compensation.md rule 3). A call arrives one round trip
/// plus the client's presentation delay after the moment it shows. The server measures the first part itself and
/// learns the second from the calls. A view time outside that window is moved to its edge, never refused.
/// </summary>
internal sealed class ViewTimeJudge
{
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT tuning: ticks a view time may differ from the expected one on a steady link")]
    public const int SlackTicks = 3;

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT tuning: a slow client shows a frame of three ticks on top of the six of its presentation delay")]
    public const int MaxDelayTicks = 9;

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT tuning: what PresentationClock may add on a link with jitter")]
    public const int JitterDelayTicks = PresentationClock.MaxDelayTicks - 6;

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT tuning: seconds after a lost packet or a stall in which calls may be late by a resend")]
    private const long LateMicros = 1_500_000;

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT tuning: a client sends every tick, so this silence is a stall of its machine or its link")]
    private const long SilenceMicros = 100_000;

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT tuning: silence beyond this earns no more room")]
    private const long MaxSilenceMicros = 1_000_000;

    private const long Fraction = NetTimeline.Fraction;
    private const int Weight = 16;

    private bool _started;
    private long _delay;
    private long _lastNow = -1, _lastView, _lost, _lateUntil, _stalledUntil, _heard = -1, _silence;

    /// <summary>The client's presentation delay in ticks times <see cref="NetTimeline.Fraction"/>.</summary>
    public long Delay => _delay;

    /// <summary>The longest round trip this link explains without a loss or a stall, in the same unit. 0 before the first measurement.</summary>
    public static long RoundTrip(NetStats link) =>
        link.HasRtt ? Math.Max(Ticks(link.RttMicros), Ticks(link.LastRttMicros)) + Slack(link) : 0;

    private static long Slack(NetStats link) => SlackTicks * Fraction + 2 * Ticks(link.JitterMicros);

    /// <summary>Notes when the client was last heard (once a tick and before each call).</summary>
    public void Hear(long received)
    {
        if (_heard >= 0 && received - _heard > SilenceMicros)
        {
            _silence = Math.Min(received - _heard, MaxSilenceMicros);
            _stalledUntil = Math.Max(_stalledUntil, received + _silence + LateMicros);
        }

        _heard = received;
    }

    /// <summary>
    /// The view time to use for a call that arrived at server time <paramref name="now"/>. <paramref name="stall"/> is
    /// how long the server itself has just stood still. A call older than <paramref name="ceiling"/> is the ceiling's
    /// business and is not counted here.
    /// </summary>
    public long Judge(long view, long now, long micros, long stall, long ceiling, NetStats link, NetGuardStats guards)
    {
        // No round trip measured yet: only the ceiling holds.
        if (view < 0 || !link.HasRtt) return view;

        if (now < _lastNow)
        {
            // Another world with its own clock.
            _started = false;
            _lastNow = -1;
        }

        if (link.InPacketsLost != _lost)
        {
            _lost = link.InPacketsLost;
            _lateUntil = micros + LateMicros;
        }

        // After a stall the round trips measured across it are wrong, and the client may be ahead of this machine.
        if (stall > 0) _stalledUntil = Math.Max(_stalledUntil, micros + stall + LateMicros);
        bool stalled = micros < _stalledUntil;

        // A client delays the other players more only when its packets come unevenly. The server sees that in the round trips.
        long jitter = 2 * Ticks(link.JitterMicros);
        long slack = Slack(link);
        long longest = MaxDelayTicks * Fraction + Math.Min(jitter, JitterDelayTicks * Fraction);
        long rtt = Ticks(link.RttMicros), last = Ticks(link.LastRttMicros);
        long age = now - view;
        if (!_started)
        {
            _started = true;
            _delay = Math.Clamp(age - Math.Min(rtt, last), 0, longest);
        }

        // A lost packet is sent again after about a round trip, and everything behind it waits.
        long late = stalled || micros < _lateUntil ? Math.Max(rtt, last) + slack + Ticks(stall) : 0;
        if (stalled) late += Ticks(_silence);
        else _silence = 0;
        long newest = stalled ? 0 : Math.Max(0, Ticks(link.MinimumRttMicros) + _delay - slack);
        long oldest = RoundTrip(link) + _delay + late;
        if (_lastNow >= 0)
        {
            // What a client shows never runs backwards.
            oldest = Math.Max(newest, Math.Min(oldest, now - _lastView + SlackTicks * Fraction));
        }

        long judged = now - Math.Clamp(age, newest, oldest);
        if (!stalled)
        {
            if (judged != view && now - judged < ceiling) guards.Count(NetGuard.CombatViewTime);
            long delay = Math.Min(now - judged - Math.Min(rtt, last), _delay + slack);
            _delay = Math.Clamp(_delay + (delay - _delay) / Weight, 0, longest);
        }

        _lastNow = now;
        _lastView = Math.Max(_lastView, judged);
        return judged;
    }

    private static long Ticks(long micros) => micros * Sim.Hz * Fraction / 1_000_000;
}
