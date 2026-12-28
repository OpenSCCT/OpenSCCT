using System.Threading;

namespace OpenScct.Net;

/// <summary>A check that can hold back, skip or repair something on a connection (docs/NETCODE.md).</summary>
public enum NetGuard
{
    /// <summary>Client: a snapshot was against one that is not here. Never happens while an acknowledgement means "taken in".</summary>
    SnapshotBaselineMissing,

    /// <summary>A pawn's history was longer than the rings: its viewer started again from a whole snapshot. Counts after a long outage.</summary>
    SnapshotHistoryResync,

    /// <summary>An enemy went out of sight and his place is no longer sent. Counts in ordinary play.</summary>
    SnapshotUnseen,

    Count,
}

/// <summary>How often each <see cref="NetGuard"/> acted. May be counted from any thread.</summary>
public sealed class NetGuardStats
{
    private readonly long[] _counts = new long[(int)NetGuard.Count];

    public long this[NetGuard guard] => Interlocked.Read(ref _counts[(int)guard]);

    public void Count(NetGuard guard) => Interlocked.Increment(ref _counts[(int)guard]);
}
