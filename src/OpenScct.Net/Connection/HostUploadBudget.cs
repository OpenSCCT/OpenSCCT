using System;
using System.Collections.Generic;

namespace OpenScct.Net;

/// <summary>
/// A host's whole upload shared out between its clients (<see cref="NetDriverSettings.MaxUploadRate"/>, an OpenSCCT
/// addition; spec/net/modern-synchronization.md, "Send rate and shares"). Each client gets what it uses while there is
/// enough. When there is not, the clients that want least are served whole and the others split the rest evenly, so
/// one joining player cannot take the upload of everybody else. When half of the clients or more report congestion
/// together, the link they share is the host's own, so the total follows what was delivered and climbs back from there.
/// </summary>
internal sealed class HostUploadBudget
{
    private const long Interval = 100_000;
    private const long TogetherMicros = 1_000_000;
    private const float Growth = 1.01f;
    private const int Headroom = 4000;

    private readonly int _ceiling;
    private long _lastShare = long.MinValue / 2;
    private long _lastCut = long.MinValue / 2;
    private int _sharedAmong;

    public HostUploadBudget(int ceiling)
    {
        _ceiling = ceiling;
        Rate = ceiling;
    }

    /// <summary>Bytes per second for all clients together; never above the setting.</summary>
    public int Rate { get; private set; }

    /// <summary>Shares the upload out. True when the total was cut.</summary>
    public bool Share(List<NetConnection> connections, long now)
    {
        int count = 0;
        for (int i = 0; i < connections.Count; i++)
        {
            if (Counts(connections[i])) count++;
        }

        if (count == 0 || (now - _lastShare < Interval && count == _sharedAmong))
        {
            return false;
        }

        bool cut = false;
        if (now - _lastShare >= Interval)
        {
            cut = Adapt(connections, count, now);
        }

        _lastShare = now;
        _sharedAmong = count;

        // Give everyone the least anyone still wants or an even part of the rest, whichever is less, until it is used up.
        long left = Rate;
        int open = count;
        for (int i = 0; i < connections.Count; i++) connections[i].Allowance = Counts(connections[i]) ? 0 : connections[i].SendRate;
        while (open > 0 && left >= open)
        {
            long step = left / open;
            for (int i = 0; i < connections.Count; i++)
            {
                NetConnection c = connections[i];
                if (Counts(c) && Wanted(c) > c.Allowance) step = Math.Min(step, Wanted(c) - c.Allowance);
            }

            open = 0;
            for (int i = 0; i < connections.Count; i++)
            {
                NetConnection c = connections[i];
                if (!Counts(c) || Wanted(c) <= c.Allowance) continue;
                c.Allowance += (int)step;
                left -= step;
                if (Wanted(c) > c.Allowance) open++;
            }
        }

        // What nobody asked for is there for whoever has a sudden burst.
        if (left > 0)
        {
            for (int i = 0; i < connections.Count; i++)
            {
                NetConnection c = connections[i];
                if (Counts(c)) c.Allowance = (int)Math.Min(c.SendRate, c.Allowance + left / count);
            }
        }

        return cut;
    }

    private bool Adapt(List<NetConnection> connections, int count, long now)
    {
        int congested = 0;
        long delivered = 0;
        for (int i = 0; i < connections.Count; i++)
        {
            if (!Counts(connections[i]) || connections[i].Rate is not { } rate) continue;
            if (now - rate.LastCutTime < TogetherMicros) congested++;
            delivered += rate.DeliveryRate;
        }

        if (congested >= 2 && congested * 2 >= count)
        {
            if (now - _lastCut >= TogetherMicros)
            {
                _lastCut = now;
                long floor = 0;
                for (int i = 0; i < connections.Count; i++) if (Counts(connections[i])) floor += connections[i].Rate?.Minimum ?? 0;
                Rate = (int)Math.Min(Rate, Math.Max(floor, delivered * 9 / 10));
                return true;
            }
        }
        else if (Rate < _ceiling)
        {
            Rate = (int)Math.Min(_ceiling, Rate * Growth + 1f);
        }

        return false;
    }

    private static bool Counts(NetConnection c) => !c.IsLocal && c.State != EConnectionState.USOCK_Closed;

    private static int Wanted(NetConnection c) => c.IsTight || c.Rate is not { } rate
        ? c.SendRate
        : (int)Math.Min(c.SendRate, rate.UsedRate * 3 / 2 + Headroom);
}
