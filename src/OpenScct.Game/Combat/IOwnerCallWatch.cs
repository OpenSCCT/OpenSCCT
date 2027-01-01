namespace OpenScct.Game.Combat;

/// <summary>The server checks on an owner's calls, by name (counted by the netcode as <c>NetGuard.Combat*</c>).</summary>
public enum OwnerCheck
{
    BadNumber,
    SelfDamage,
    BlastFlight,
    DyingPush,
    FallHit,
    Drop,
    GrabRelease,
    Elbow,
    ShotRate,
    ShotBurst,
    ShotNumber,
    ShotHolstered,
    ShotReload,
    ShotBattery,
    ShotMuzzle,
    WeaponSound,
    FireMode,
    GadgetState,
    GadgetRate,
    GadgetCharge,
    GadgetPlace,
    GadgetMuzzle,
    ChargeReport,
    Refill,
    Cloak,
    Camera,
    Throw,
    Torch,
    Modem,
    Gift,
}

/// <summary>
/// What the netcode tells the checks on owner calls and what they tell it (<see cref="OwnerCallGuard"/>): the network's
/// clock, which keeps real time when a stalled server drops ticks, the length of the last stall, and the counters.
/// </summary>
public interface IOwnerCallWatch
{
    /// <summary>Seconds of the network's clock.</summary>
    float Now { get; }

    /// <summary>Seconds the server just stood still. The calls of that time arrive at once, however honest they are.</summary>
    float Stall { get; }

    /// <summary>A check refused or changed a call.</summary>
    void Refused(OwnerCheck check);

    /// <summary>How close an accepted call came to a check's limit (its largest value is kept for diagnostics).</summary>
    void Measured(OwnerCheck check, float value);
}
