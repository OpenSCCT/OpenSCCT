using System;
using System.Threading;

namespace OpenScct.Net;

/// <summary>A check that can hold back, limit or refuse something a player's machine sent.</summary>
public enum NetGuard
{
    /// <summary>A hello was answered with a cookie (every connection, once for each address: not a refusal).</summary>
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

    /// <summary>A player's key did not count: their game signed it for another server.</summary>
    KeyForOtherServer,

    /// <summary>A map load was still being reported at its hard limit.</summary>
    LoadLimit,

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

    /// <summary>A handshake message was changed on the way or made up.</summary>
    HandshakeInvalid,

    /// <summary>A hello had to be sent again: too many were waiting.</summary>
    HandshakeQueue,

    /// <summary>A server answered whose key is not the one the master named.</summary>
    WrongHost,

    /// <summary>A packet was not sealed by the other side of its connection.</summary>
    ForgedPacket,

    /// <summary>A packet came twice, or far too late (networks repeat packets by themselves: not a refusal).</summary>
    RepeatedPacket,

    /// <summary>A player's packets came from a new address, which was asked first (not a refusal).</summary>
    AddressChecked,

    /// <summary>
    /// Client: a snapshot was against one that never came. Always 0, because a client acknowledges a packet only once
    /// its snapshots are taken in, and the server's baselines are acknowledged ones.
    /// </summary>
    SnapshotBaselineMissing,

    /// <summary>A pawn's history was longer than the rings: its viewer started again from a whole snapshot. Counts after a long outage.</summary>
    SnapshotHistoryResync,

    /// <summary>An enemy went out of sight and their place is no longer sent. Counts in ordinary play.</summary>
    SnapshotUnseen,

    // What an owner claims in a combat or gadget call (spec/combat/damage-pipeline.md, "Owner calls").
    CombatBadNumber,
    CombatSelfDamage,
    CombatBlastFlight,
    CombatDyingPush,
    CombatFallHit,
    CombatDrop,
    CombatGrab,
    CombatGrabRelease,
    CombatElbow,
    CombatShotRate,
    CombatShotBurst,
    CombatShotNumber,
    CombatShotHolstered,
    CombatShotReload,
    CombatShotBattery,
    CombatShotMuzzle,
    CombatWeaponSound,
    CombatFireMode,
    CombatGadgetState,
    CombatGadgetRate,
    CombatGadgetCharge,
    CombatGadgetPlace,
    CombatGadgetMuzzle,
    CombatChargeReport,
    CombatRefill,
    CombatCloak,
    CombatCamera,
    CombatThrow,
    CombatTorch,
    CombatModem,
    CombatGift,
    CombatViewTime,
    CombatViewTimeCeiling,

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

    /// <summary>The checks that acted, "name=count" separated by spaces; empty when none did.</summary>
    public string Describe()
    {
        string text = "";
        for (NetGuard g = 0; g < NetGuard.Count; g++)
        {
            if (this[g] != 0)
            {
                text += (text.Length == 0 ? "" : " ") + g + "=" + this[g];
            }
        }

        return text;
    }
}
