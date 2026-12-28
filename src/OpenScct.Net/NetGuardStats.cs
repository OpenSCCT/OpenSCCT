namespace OpenScct.Net;

/// <summary>
/// The limits that can hold back, skip or refuse something on a connection (docs/NETCODE.md). Ordinary play on a link
/// that carries it leaves every counter at zero except the ones that say so.
/// </summary>
public enum NetGuard
{
    /// <summary>A connection was closed: <see cref="K.MaxHeldBunches"/> reliable bunches were waiting to be sent.</summary>
    LinkReliableWindow,

    /// <summary>A reliable bunch waited on the sending side. Counts on a full link.</summary>
    LinkReliableHeld,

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

/// <summary>How often each limit acted.</summary>
public sealed class NetGuardStats
{
    private readonly long[] _counts = new long[(int)NetGuard.Count];

    public long this[NetGuard guard] => _counts[(int)guard];

    public void Count(NetGuard guard) => _counts[(int)guard]++;
}
