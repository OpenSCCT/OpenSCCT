using OpenScct.Provenance;

namespace OpenScct.TestBots;

/// <summary>Tuning of the test bots. These are not values of the original game.</summary>
public static class BotK
{
    /// <summary>
    /// Longest drop a spy plans (uu). Costs at most about 11 hp (Fell_MinHeightForDmg 600, full damage at
    /// Fell_MaxHeightForDmg 1500). SteeE's spies need it to leave their roof.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "SPawnAttaque defaults Fell_MinHeightForDmg 600, Fell_MaxHeightForDmg 1500")]
    public const float SpyMaxDrop = 700f;

    /// <summary>Height for the spy's walk graph (uu). A spy bot walks crouched, which is its start stance.</summary>
    [Provenance(ProvenanceKind.Decoded, "SBasePawn defaults CrouchHeight 50, CollisionRadius 35")]
    public const float SpyHeight = 50f;

    /// <summary>Longest drop a merc plans (uu), below its damage height (Fell_MinHeightForDmg 450).</summary>
    [Provenance(ProvenanceKind.Decoded, "SPAWNDEFENSE defaults Fell_MinHeightForDmg 450; the bot keeps 50 uu under it")]
    public const float MercMaxDrop = 400f;

    /// <summary>Distance at which a waypoint may be passed when the next is in a clear line (uu).</summary>
    public const float WaypointReach = 36f;

    /// <summary>Horizontal distance at which a waypoint is always passed (uu).</summary>
    public const float WaypointArrive = 12f;

    /// <summary>Time without 24 uu of progress before the bot plans again (s).</summary>
    public const float StuckSeconds = 1.5f;

    /// <summary>Horizontal distance at which a goal is reached (uu).</summary>
    public const float GoalReach = 20f;

    /// <summary>Gap to a pawn ahead below which a walker strafes right past it (uu).</summary>
    public const float PassingClearance = 50f;

    /// <summary>How long a walker blocked by another pawn backs away from it (s).</summary>
    public const float GiveWaySeconds = 1f;

    /// <summary>Shortest and longest wait after backing away, drawn anew each time (s).</summary>
    public const float GiveWayWaitMin = 0.3f;

    public const float GiveWayWaitMax = 1.8f;

    /// <summary>How far a direction must be clear to back away in it (uu).</summary>
    public const float GiveWayProbe = 96f;

    /// <summary>Range at which a merc fights a spy it can see (uu).</summary>
    public const float MercEngageRange = 2000f;

    /// <summary>Range at which a merc fires at a walking spy (uu). Short, to save ammunition.</summary>
    public const float MercMovingTargetRange = 600f;

    /// <summary>Speed below which a spy counts as standing still (uu/s, on the merc's machine).</summary>
    public const float StillSpeed = 40f;

    /// <summary>How long a raiding spy stands at each stop (s).</summary>
    public const float RaidLoiterSeconds = 6f;

    /// <summary>Length of a burst and the pause after it (s). Spread grows with every bullet.</summary>
    public const float MercBurstSeconds = 0.3f;

    public const float MercBurstPause = 0.35f;

    /// <summary>A merc does not fire with a teammate this close to the line of fire (uu).</summary>
    public const float FriendlyClearance = 60f;

    /// <summary>How far below a spy's centre a merc aims (uu): a crouched spy's chest.</summary>
    public const float MercAimDrop = 20f;

    /// <summary>Nearest and farthest guard post from a use spot, which a merc must not stand on (uu).</summary>
    public const float GuardMinDistance = 150f;

    public const float GuardMaxDistance = 300f;

    /// <summary>Eye height above the pawn's centre for line of sight tests (uu).</summary>
    public const float EyeHeight = 60f;
}
