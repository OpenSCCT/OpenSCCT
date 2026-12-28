using System;
using System.Threading;

namespace OpenScct.Net;

/// <summary>A check that can hold back, limit or refuse something a player's machine sent.</summary>
public enum NetGuard
{
    /// <summary>A connection request was answered with a cookie (every connection, once: not a refusal).</summary>
    CookieAsked,

    /// <summary>A connection was refused: too many peers of one address.</summary>
    PeersPerAddress,

    /// <summary>A full server dropped one of many peers of an address that never logged in, for a newcomer.</summary>
    StrangerMadeRoom,

    /// <summary>A peer that never logged in was dropped.</summary>
    StrangerDropped,

    /// <summary>A build from before the return-path check was refused.</summary>
    LegacyPeers,

    /// <summary>A relayed player has to wait: too many are still logging in.</summary>
    RelayStrangersWait,

    /// <summary>An admin password was not looked at, since the player's last wrong one was moments ago.</summary>
    AdminPasswordWait,

    /// <summary>A player's key did not count: his game signed it for another server.</summary>
    KeyForOtherServer,

    /// <summary>A map load was still being reported at its hard limit.</summary>
    LoadLimit,

    /// <summary>A connection was closed: <see cref="K.ReliableWindow"/> reliable bunches of one channel in a row unacknowledged.</summary>
    LinkReliableWindow,

    /// <summary>A connection was closed: it sent more bunches ahead of a missing one than are kept.</summary>
    LinkReliableQueue,

    /// <summary>A property too long for a packet was left out.</summary>
    LinkPropertyTooLong,

    /// <summary>A one-shot actor lost the properties that did not fit in its only packet.</summary>
    LinkOneShotTooLong,

    /// <summary>An acknowledgement of a packet that was never sent was ignored.</summary>
    LinkAckNeverSent,

    /// <summary>A send rate was cut. Counts on a full link.</summary>
    LinkRateCut,

    /// <summary>A host's total upload was cut. Counts on a full upload.</summary>
    LinkUploadCut,

    /// <summary>The budget saved up in a pause was capped. Counts after a hitch longer than a tenth of a second.</summary>
    LinkHitchBurst,

    /// <summary>A pawn's snapshot waited because its viewer is short of budget and has nearer ones.</summary>
    LinkPawnSpacing,

    /// <summary>A frame shared its packet with the next one. Counts on a full link below 16 KB/s.</summary>
    LinkSharedPacket,

    /// <summary>Client: displayed time waited for a silent server. Counts in an outage longer than a tenth of a second.</summary>
    LinkDisplayTimeHeld,

    Count,
}

/// <summary>
/// How often each <see cref="NetGuard"/> acted, so a check that hits honest players shows up in tests and logs. May be
/// counted from any thread.
/// </summary>
public sealed class NetGuardStats
{
    private readonly long[] _counts = new long[(int)NetGuard.Count];

    public long this[NetGuard guard] => Interlocked.Read(ref _counts[(int)guard]);

    public void Count(NetGuard guard) => Interlocked.Increment(ref _counts[(int)guard]);
}
