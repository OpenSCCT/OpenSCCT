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
