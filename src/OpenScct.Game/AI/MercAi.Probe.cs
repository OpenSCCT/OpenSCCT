using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>How a merc feels for a spy he does not see but takes to be right there (play choices).</summary>
[Provenance(ProvenanceKind.Estimated, "Bot play choice: OpenSCCT's own numbers for probing for a spy in his suit")]
public static class ProbeK
{
    /// <summary>He suspects somebody at a place for this long (s), and tries this often at most.</summary>
    public const float SuspectSeconds = 7f;

    public const int Tries = 3;

    /// <summary>The time from one try to the next (s).</summary>
    public const float GapLeast = 1.6f, GapMost = 4f;

    /// <summary>A swing at a place this near (uu), somebody heard this near, and a burst no farther than this.</summary>
    public const float StrikeRange = 125f, HeardRange = 450f, BurstRange = 1100f;

    /// <summary>He strikes where he takes the spy to be, or this far beside it at most (uu).</summary>
    public const float Scatter = 70f;

    /// <summary>He goes for a spy he has just walked into this much more readily.</summary>
    public const float FeltWill = 0.35f;

    /// <summary>How often a chance of a burst is taken, of the merc's will to shoot blind.</summary>
    public const float BurstShare = 0.4f;

    /// <summary>One burst (s).</summary>
    public const float BurstSeconds = 0.6f;

    /// <summary>A floor this much higher or lower is out of his reach (uu).</summary>
    public const float LevelReach = 90f;

    /// <summary>He stares at a shimmer he cannot make out this long (s), then lets this place be for so long.</summary>
    public const float StareSeconds = 5f, ShrugSeconds = 20f, ShrugRadius = 120f;

    /// <summary>The aim error at a shimmer, against a body.</summary>
    public const float ShimmerSpread = 1.5f;
}

/// <summary>
/// A spy may stand in his suit where the merc sees nobody: he bumped into something, a step sounded right there, a spy was
/// gone from one moment to the next, or the air shimmers. Now and then he strikes at the place, spends a short burst on it or
/// runs the laser over it, each by what he likes. All of it goes to places he remembers, felt or heard, never to where
/// the spy is.
/// </summary>
public sealed partial class MercAi
{
    private enum ProbeAct : byte { None, Strike, Burst }

    private SimRandom? _probeRandom;
    private AiContact? _suspect;
    private FVector _suspectAt, _probeAt;
    private float _suspectUntil = -100f, _probeNext, _probeSince, _probeHeard = -100f;
    private int _probesLeft;
    private bool _suspectFelt, _probeLaser, _goesAtPlace;
    private ProbeAct _probing;
    private FVector _shrugAt;
    private float _shrugUntil = -100f;

    /// <summary>Swings and bursts at a place where he only took a spy to be, and charges at one (diagnostics).</summary>
    public int ProbeStrikes { get; private set; }

    public int ProbeBursts { get; private set; }

    public int PlaceCharges { get; private set; }

    /// <summary>Where he strikes or fires on a suspicion (tests), or null.</summary>
    internal FVector? ProbePoint => _probing == ProbeAct.None ? null : _probeAt;

    /// <summary>A stream of its own: the other choices of a seeded match keep theirs.</summary>
    private SimRandom ProbeRandom => _probeRandom ??= World.Level.World.CreateRandom(1000 + Bot.Index, 84);

    private void DropProbe()
    {
        _suspect = null;
        _probing = ProbeAct.None;
    }

    /// <summary>An oddity he has looked at for long enough and takes for nothing, until it moves or he learns more.</summary>
    private bool Shrugged(AiContact c, float now) => c.Shimmers && now < _shrugUntil && (c.Position - _shrugAt).SizeSquared() < ProbeK.ShrugRadius * ProbeK.ShrugRadius;

    /// <summary>The merc can walk to <paramref name="place"/> and lay hands on whoever is there.</summary>
    private bool InReach(FVector place) => MathF.Abs(place.Z - Pawn.Location.Z) < ProbeK.LevelReach &&
        (place - Pawn.Location).SizeSquared() < AiK.MercChargeReach * AiK.MercChargeReach;

    /// <summary>He has reason to think that a spy he does not see is at <paramref name="at"/>.</summary>
    private void Suspect(AiContact c, FVector at, float now, bool felt = false)
    {
        bool same = ReferenceEquals(c, _suspect) && now < _suspectUntil;
        _suspect = c;
        _suspectAt = at;
        _suspectUntil = now + ProbeK.SuspectSeconds;
        _suspectFelt = felt;
        if (felt) _probeNext = MathF.Min(_probeNext, now + Bot.ReactionTime);
        if (same) return;
        _probesLeft = ProbeK.Tries;
        _probeLaser = ProbeRandom.FRand() < Bot.Utility;
        _probeNext = now + Bot.ReactionTime + (felt ? 0f : ProbeRandom.RandRange(.3f, 1.2f));
    }

    /// <summary>As if he had just walked into somebody at <paramref name="at"/> (tests).</summary>
    internal void SuspectForTest(AiContact c, FVector at, float now)
    {
        _feltAt = now;
        _feltSpot = at;
        Suspect(c, at, now, felt: true);
    }

    /// <summary>What tells of somebody there without showing him.</summary>
    private void LookForSuspects(float now)
    {
        if (now - _probeHeard < 0.25f && now >= _probeHeard) return;
        _probeHeard = now;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Visible && !c.Shimmers || c.Visible && c.Confirmed) continue;
            FVector eye = AiSight.Eye(Pawn);
            float away = (c.Position - eye).Size();
            if (c.Shimmers)
            {
                // The air shimmers where he has just walked into something solid: that is a spy.
                if (now - _feltAt < MercAiK.FeltAgainSeconds && NavFollower.Horizontal(c.Position - _feltSpot) < MercAiK.FeltAgainRadius) c.Spot = MathF.Max(1.3f, c.Spot);
                if (away < ProbeK.BurstRange) Suspect(c, c.Position, now);
                return;
            }

            // Heard right there, in a lit place in plain view, with nobody in it.
            if (c.Source == AiContactSource.Heard && now - c.Time < 1f && c.Confidence >= 0.45f && away < ProbeK.HeardRange &&
                AiSight.InView(c.Position - eye, Pc.Rotation, Pc.FovAngle) && World.LineOpen(eye, c.Position) && !World.SmokeBetween(eye, c.Position) &&
                World.LightAround(c.Position - new FVector(0f, 0f, AiK.SpyCrouchHeight)) > ThroughK.LitPlace)
            {
                Suspect(c, c.Position, now);
                return;
            }
        }
    }

    private bool ProbesWithLaser(float now) => _probeLaser && now < _suspectUntil && _suspect is not null && Goal is GInvestigate or GGuard;

    /// <summary>A swing or a short burst at the place he suspects. True while it has the merc.</summary>
    private bool Probe(float now, ref AiPlan plan)
    {
        if (Goal is not (GGuard or GInvestigate or GAlarm or GRespond or GErrand) || _target is not null || OpeningWay || _trapApproach || ErrandAtWork ||
            Pc.bBinocularVision || Pawn is not SPAWNDEFENSE merc || merc.bIsCrouched || merc.Physics != EPhysics.PHYS_Walking)
        {
            _probing = ProbeAct.None;
            return false;
        }

        LookForSuspects(now);
        if (_suspect is not { } c || now >= _suspectUntil || AiMemory.IsDead(c.Pawn) || c.Visible && c.Confirmed)
        {
            DropProbe();
            return false;
        }

        if (_probing == ProbeAct.None)
        {
            if (now < _probeNext || _probesLeft <= 0) return false;
            float away = (_suspectAt - merc.Location).Size();
            bool strike = away < ProbeK.StrikeRange && MathF.Abs(_suspectAt.Z - merc.Location.Z) < ProbeK.LevelReach;
            // Not there yet: the walk to the place goes on, and what he does there keeps.
            float will = strike ? (Difficulty.MeleeUse <= 0f ? 0f : (Difficulty.MeleeUse * FightMelee * .6f) + (_suspectFelt ? ProbeK.FeltWill : 0f))
                : BlindWill * ProbeK.BurstShare * (1f + (.5f * Press));
            _probeNext = now + (ProbeRandom.RandRange(ProbeK.GapLeast, ProbeK.GapMost) * Bot.Personality.Tempo);
            _probesLeft--;
            if (ProbeRandom.FRand() >= will || !strike && (away > ProbeK.BurstRange || !BurstReaches(_suspectAt))) return false;
            float beside = _suspectFelt || c.Shimmers ? 15f : ProbeK.Scatter;
            _probeAt = _suspectAt + new FVector(ProbeRandom.RandRange(-beside, beside), ProbeRandom.RandRange(-beside, beside), 0f);
            _probing = strike ? ProbeAct.Strike : ProbeAct.Burst;
            _probeSince = now;
        }

        plan.Keys = default;
        plan.MoveYaw = null;
        LookAt(_probeAt, ref plan);
        plan.Tolerance = 65536;
        float error = AimErrorTo(_probeAt);
        if (now - _probeSince > 1.5f)
        {
            _probing = ProbeAct.None;
            return false;
        }

        if (_probing == ProbeAct.Strike)
        {
            // Turned to it, one press: the spin when it is ready, else the elbow. Whom it hits is the game's business.
            if (error > 25f || now - _useAt < 0.25f) return true;
            _probing = ProbeAct.None;
            if (!SwingAllowed(now, merc)) return false;
            _useAt = now;
            ProbeStrikes++;
            CloseStrikes++;
            plan.Keys.bUsing = 1;
            return true;
        }

        if (now - _probeSince > ProbeK.BurstSeconds + Bot.ReactionTime)
        {
            _probing = ProbeAct.None;
            _burstStart = -1f;
            return false;
        }

        int before = Bursts;
        Shoot(now, _probeAt, 4f, ref plan, reaches: true);
        if (Bursts > before) ProbeBursts++;
        return true;
    }

    private bool BurstReaches(FVector place) => Pawn.MyWeapon is SWeaponDefense { ClipAmmo: > 0 } gun && World.LineOpen(AiSight.Eye(Pawn), place) &&
        !World.SmokeBetween(AiSight.Eye(Pawn), place) && !TeammateInTheWay(place) && ThroughShot.Reaches(World, Pawn, gun.GetFireStart(), place, _throughHits);

    /// <summary>The Use key alone would swing now, by the controller's own rules, and hit no mate.</summary>
    private bool SwingAllowed(float now, SPAWNDEFENSE merc) => Difficulty.MeleeUse > 0f && merc.MyWeapon is { } rifle &&
        Pc.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal) && !(Pc.IManager?.HasUsableInteractions() ?? false) &&
        (SpinReady(now, merc, rifle, Pc.GameReplicationInfo) || ElbowReady(rifle, Pc.GameReplicationInfo)) && !MateNear(merc);

    /// <summary>
    /// He saw the spy vanish close by, on his own floor: he runs him down where he takes him to be, or strikes there. From
    /// farther off, and at one on a ledge, he shoots.
    /// </summary>
    private bool GoesAtPlace(FVector place, float now, ref AiPlan plan)
    {
        if (!_goesAtPlace || Pawn is not SPAWNDEFENSE merc || merc.bIsCrouched || now - _useAt < 0.25f || !InReach(place) ||
            _blindFor is not { } c || now - c.VisibleSince < Bot.ReactionTime) return false;
        float dist = (place - merc.Location).Size();
        if (dist < ProbeK.StrikeRange)
        {
            if (AimErrorTo(place) > 25f || !SwingAllowed(now, merc)) return false;
            _goesAtPlace = false;
            ProbeStrikes++;
            CloseStrikes++;
        }
        else
        {
            if (dist < AiK.MercChargeMin || AimErrorTo(place) > AiK.MercChargeAimDegrees || !ChargeAllowed(now, merc, Pc.GameReplicationInfo) ||
                !Pc.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal) || (Pc.IManager?.HasUsableInteractions() ?? false) ||
                MateNearLine(merc.Location, place, MercAiK.ChargeMateClearance) || !ChargeRoom(merc, place, AiK.PawnRadius)) return false;
            _goesAtPlace = false;
            PlaceCharges++;
            plan.Keys.BT_Up = 1;
        }

        _useAt = now;
        plan.Keys.bUsing = 1;
        plan.Tolerance = 65536;
        return true;
    }
}
