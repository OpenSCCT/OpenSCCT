namespace OpenScct.Net;

/// <summary>
/// The server's checks on what a client sends (docs/NETCODE.md). None of them closes a connection. Honest play leaves
/// every counter at zero except the ones that say so.
/// </summary>
public enum NetGuard
{
    /// <summary>A big move's action ran, its place was not taken.</summary>
    MovePlace,

    /// <summary>A reported velocity was cut.</summary>
    MoveVelocity,

    /// <summary>The speed flag was not believed.</summary>
    MoveSpeedFlag,

    /// <summary>A zip line's pace was cut.</summary>
    MoveZipPace,

    /// <summary>Traversal points that are no GE of the map.</summary>
    MoveTraversalPoints,

    /// <summary>A pawn let go of a line too far away to hold.</summary>
    MoveHold,

    /// <summary>A reposition target out of reach or behind a wall.</summary>
    MoveRepositionTarget,

    /// <summary>A number that is not finite in an action call.</summary>
    MoveNotFinite,

    /// <summary>A new lifetime asked for so often that it had to wait.</summary>
    MoveResynchronizationWait,

    /// <summary>A command waited for simulation time. Counts after an outage of the link as well.</summary>
    MoveCreditWait,

    /// <summary>A step without input. Counts in an outage longer than half a second.</summary>
    MoveWithoutInput,

    /// <summary>A command whose time had passed. Counts after an outage longer than half a second.</summary>
    MoveLateInput,

    Count,
}

/// <summary>How often each check acted.</summary>
public sealed class NetGuardStats
{
    private readonly long[] _counts = new long[(int)NetGuard.Count];

    public long this[NetGuard guard] => _counts[(int)guard];

    public void Count(NetGuard guard) => _counts[(int)guard]++;
}
