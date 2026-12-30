using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using CK = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.AI;

/// <summary>
/// The camouflage suit: put on with its key to let a merc walk past, to finish a hack with one on his way, to hide where
/// it is not dark, and to walk past a camera. It runs down in about twelve seconds, needs a slow walk and empty hands,
/// fails in rain and glows in EMF (docs/AI.md, "The camouflage suit").
/// </summary>
public sealed partial class SpyAi
{
    private float _cloakKeyAt = -100f;
    private float _cloakLookAt = -100f;
    private float _cloakUntil = -100f;
    private float _cloakRollAt = -100f;
    private bool _cloakRollOk;
    private float _cloakCameraUntil = -100f;
    private bool _cloakStill;
    private float _cloakWaitFrom = -100f;

    /// <summary>Times the suit was put on.</summary>
    public int Cloaks { get; private set; }

    /// <summary>The suit is on, or coming up.</summary>
    internal bool Cloaked => Pawn is SPawnAttaque { DesiredGlassEffect: CK.FullGlass };

    /// <summary>
    /// The suit is on and hides him from somebody at <paramref name="eye"/> without EMF: still, or far enough off, or in the
    /// dark. On the move near a merc the air shimmers (<see cref="AiShimmer"/>, the rule the mercs see by).
    /// </summary>
    internal bool SuitHidesFrom(FVector eye) => Cloaked && AiShimmer.Strength((AiSight.BodyCenter(Pawn) - eye).Size(),
        NavFollower.Horizontal(Pawn.Velocity), AiShimmer.Light(World, Pawn, eye), 0f) < AiShimmer.Sure;

    private float CloakSecondsLeft => Pawn is SPawnAttaque spy && spy.GlassEffectEnergyUsePerTick > 0f
        ? spy.EnergyLevel / spy.GlassEffectEnergyUsePerTick : 0f;

    /// <summary>The suit would come on once he is slow enough: the host allows it, his hands are empty, it is dry, and nobody wears EMF.</summary>
    private bool CloakPossible => Pc.HostRules is not { CloakDisabled: true } && Pawn is SPawnAttaque { CurrentRainVolume: null, bStickyShocking: false, WeaponLoaded: 0, bWeaponTransit: false, HandItem: null } &&
        Bot.Gadgets.Active == SpyGadgetAct.None && !InMelee && Goal is not (GShock or GDrop) && !WatchedInEmf();

    /// <summary>
    /// Past a camera in the suit rather than with a shot: with mercs about to hear it, or no pistol. True while he stops to
    /// put it on.
    /// </summary>
    internal bool CloakPastCamera(float now, ref AiPlan plan)
    {
        if (!Cloaked && (!CloakPossible || CloakSecondsLeft < SpyAiK.CloakCameraSeconds ||
            !MercsAbout(now) && Pawn.MyWeapon is SWeaponAttaque)) return false;
        _cloakCameraUntil = now + 1f;
        if (Cloaked) return true;
        plan.Keys.BT_Up = plan.Keys.BT_Down = plan.Keys.BT_Left = plan.Keys.BT_Right = 0;
        plan.Keys.bRoll = 0;
        return true;
    }

    /// <summary>Stands still in the suit, or to put it on, while a merc goes by. The walk rests meanwhile.</summary>
    private bool StandsInSuit(float now, ref AiPlan plan)
    {
        if (now - _cloakLookAt >= SpyAiK.CloakLookSeconds || now < _cloakLookAt)
        {
            _cloakLookAt = now;
            if (CloakReason(now, out bool still))
            {
                _cloakUntil = now + SpyAiK.CloakLinger;
                _cloakStill = still;
            }
            else if (_cloakStill && StandingIsOver(now))
            {
                _cloakUntil = now;
                _cloakStill = false;
            }
        }

        // A shock he has decided on is fired, not waited out.
        if (Goal == GShock && _shockPhase != ShockPhase.None)
        {
            _cloakUntil = now;
            _cloakStill = false;
        }

        if (!_cloakStill || now >= _cloakUntil || AtTerminal || InMelee || !(Cloaked ? CloakSecondsLeft > 0.3f : CloakPossible)) return false;
        plan.Crouched = true;
        // Standing still on purpose is not being stuck.
        _progressAt = _objectiveProgressAt = now;
        return true;
    }

    /// <summary>Presses the suit's key when it should go on or off, and walks slowly while it is on.</summary>
    private void Cloak(float now, ref AiPlan plan)
    {
        bool want = (now < _cloakUntil || now < _cloakCameraUntil) && (Cloaked ? CloakSecondsLeft > 0.3f && !WatchedInEmf() : CloakPossible);
        if (want)
        {
            plan.Keys.FastSpeed = false;
            plan.Keys.bRoll = 0;
            if (plan.Crouched is not null) plan.Crouched = true;
        }

        if (want == Cloaked || now - _cloakKeyAt < SpyAiK.CloakKeySeconds ||
            want && Pawn.Velocity.Size() > CK.CloakMaxSpeed) return;
        _cloakKeyAt = now;
        plan.Keys.bCloak = 1;
        if (want) Cloaks++;
    }

    /// <summary>A merc the suit would hide him from now, and whether he should stand still in it.</summary>
    private bool CloakReason(float now, out bool still)
    {
        still = false;
        if (Pawn.Physics != EPhysics.PHYS_Walking && !AtTerminal || now - Bot.HurtAt < 2f || Goal == GDivert ||
            !Cloaked && (!CloakPossible || CloakSecondsLeft < SpyAiK.CloakMinSeconds)) return false;
        bool hacking = Goal == GHack && _hack == HackPhase.Hacking && _target is not null;
        FVector body = AiSight.BodyCenter(Pawn);
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Pawn is not SPAWNDEFENSE merc || c.Confidence < 0.5f || DisabledFor(merc, now) > 1f) continue;
            float d = (c.Position - Pawn.Location).Size();
            if (hacking)
            {
                // Only for as long as it lasts, and before he is here.
                if (HackSecondsLeft(_target!) > CloakSecondsLeft + 2f || d > SpyAiK.CloakHackRange) continue;
            }
            else
            {
                if (d > SpyAiK.CloakPassRange || !World.LineOpen(c.BelievedEye, body)) continue;
                // The dark hides him already, unless the merc comes close.
                if (d > SpyAiK.TouchNotice && World.LightOn(Pawn, c.BelievedEye) < SpyAiK.DimLight) continue;
            }

            // The suit is for a merc who goes by. One who is after him, or whose way leads to where he stands, finds him.
            if (!hacking && (HuntedAt(now) || Goal == GEvade && !AtHideSpot || WalksInto(c, d, now))) continue;

            // He waits for a merc to go by, once. One who stays gets walked round.
            if (!hacking && now - _cloakWaitFrom > SpyAiK.CloakWaitSeconds && now - _cloakWaitFrom < SpyAiK.CloakAgainSeconds && now >= _cloakWaitFrom) continue;

            // Vanishing in front of a merc who looks at him only makes the merc search with EMF.
            if (!Cloaked && !hacking && d < SpyAiK.CloakSeenRange && now - c.PoseTime < SpyAiK.GrabMemorySeconds && c.Pose is { } pose &&
                ((Pawn.Location - pose.Position).SafeNormal() | pose.Rotation.Vector()) > 0.75f) continue;
            if (!Cloaked && !CloakRoll(now)) return false;
            // In the suit he stands still: on the move this near it only shimmers.
            still = !hacking;
            if (still && (now - _cloakWaitFrom >= SpyAiK.CloakAgainSeconds || now < _cloakWaitFrom)) _cloakWaitFrom = now;
            return true;
        }

        return false;
    }

    /// <summary>Standing still in the suit is no use any more: somebody is after him or walks right into him.</summary>
    private bool StandingIsOver(float now)
    {
        if (HuntedAt(now) || now - Bot.HurtAt < 2f) return true;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Pawn is SPAWNDEFENSE merc && c.Confidence >= 0.4f && DisabledFor(merc, now) <= 1f &&
                WalksInto(c, (c.Position - Pawn.Location).Size(), now)) return true;
        }

        return false;
    }

    /// <summary>The merc seen or heard a moment ago is near, and going on as he does he comes within reach of the spy.</summary>
    private bool WalksInto(AiContact c, float distance, float now)
    {
        if (distance > SpyAiK.CloakBumpRange || now - c.Time > 1.5f) return false;
        FVector way = c.Velocity + c.Drift;
        way.Z = 0f;
        if (way.Size() < SpyGadgetK.ClosingSpeed) return false;
        way = way.SafeNormal();
        FVector to = Pawn.Location - c.Position;
        to.Z = 0f;
        float ahead = to | way;
        return ahead > 0f && (to - (way * ahead)).Size() < SpyAiK.CloakBumpWidth;
    }

    /// <summary>One roll for each occasion: a practised spy thinks of the suit nearly every time.</summary>
    private bool CloakRoll(float now)
    {
        if (now - _cloakRollAt > SpyAiK.CloakRollSeconds || now < _cloakRollAt)
        {
            _cloakRollAt = now;
            _cloakRollOk = Bot.Random.FRand() < 0.3f + (0.7f * Bot.Utility);
        }

        return _cloakRollOk;
    }
}
