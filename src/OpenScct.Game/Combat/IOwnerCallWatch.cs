namespace OpenScct.Game.Combat;

/// <summary>The server checks on an owner's calls. The netcode counts them as <c>NetGuard.Combat*</c>.</summary>
public enum OwnerCheck
{
    BadNumber,
    SelfDamage,
    BlastFlight,
    DyingPush,
    FallHit,
    Drop,
    Grab,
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
/// What <see cref="OwnerCallGuard"/> exchanges with the netcode. The clock keeps real time through a stall.
/// </summary>
public interface IOwnerCallWatch
{
    /// <summary>Seconds of the network's clock.</summary>
    float Now { get; }

    /// <summary>Seconds the server just stood still. Honest calls from that time all arrive at once.</summary>
    float Stall { get; }

    /// <summary>A check refused or changed a call.</summary>
    void Refused(OwnerCheck check);

    /// <summary>How close an accepted call came to a check's limit. Diagnostics keep the largest value.</summary>
    void Measured(OwnerCheck check, float value);
}
