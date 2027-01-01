using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using CK = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.AI;

/// <summary>The camouflage suit: when to wear it and how to move in it (docs/AI.md, "The camouflage suit").</summary>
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

    /// <summary>True when the suit is on or coming on.</summary>
    internal bool Cloaked => Pawn is SPawnAttaque { DesiredGlassEffect: CK.FullGlass };

    /// <summary>True when the suit hides the spy from an eye without EMF (<see cref="AiShimmer"/>).</summary>
    internal bool SuitHidesFrom(FVector eye) => Cloaked && AiShimmer.Strength((AiSight.BodyCenter(Pawn) - eye).Size(),
        NavFollower.Horizontal(Pawn.Velocity), AiShimmer.Light(World, Pawn, eye), 0f) < AiShimmer.Sure;

    private float CloakSecondsLeft => Pawn is SPawnAttaque spy && spy.GlassEffectEnergyUsePerTick > 0f
        ? spy.EnergyLevel / spy.GlassEffectEnergyUsePerTick : 0f;

    /// <summary>True when the suit would come on at a slow walk.</summary>
    private bool CloakPossible => Pc.HostRules is not { CloakDisabled: true } && Pawn is SPawnAttaque { CurrentRainVolume: null, bStickyShocking: false, WeaponLoaded: 0, bWeaponTransit: false, HandItem: null } &&
        Bot.Gadgets.Active == SpyGadgetAct.None && !InMelee && Goal is not (GShock or GDrop) && !WatchedInEmf();

    /// <summary>Passes a camera in the suit when a shot would be heard. True while putting it on.</summary>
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

    /// <summary>Stands still in the suit, or to put it on, while a merc goes by. The walk pauses meanwhile.</summary>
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

        // Fire a shock that is already decided.
        if (Goal == GShock && _shockPhase != ShockPhase.None)
        {
            _cloakUntil = now;
            _cloakStill = false;
        }

        if (!_cloakStill || now >= _cloakUntil || AtTerminal || InMelee || !(Cloaked ? CloakSecondsLeft > 0.3f : CloakPossible)) return false;
        plan.Crouched = true;
        // Standing still on purpose does not count as stuck.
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

    /// <summary>True when the suit would help against a merc now. Also tells whether to stand still in it.</summary>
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
                // Only when the suit lasts until the hack ends, and before the merc arrives.
                if (HackSecondsLeft(_target!) > CloakSecondsLeft + 2f || d > SpyAiK.CloakHackRange) continue;
            }
            else
            {
                if (d > SpyAiK.CloakPassRange || !World.LineOpen(c.BelievedEye, body)) continue;
                // Darkness is enough unless the merc comes close.
                if (d > SpyAiK.TouchNotice && World.LightOn(Pawn, c.BelievedEye) < SpyAiK.DimLight) continue;
            }

            // The suit works on a merc who passes by. One who hunts the spy or walks right at them will find them.
            if (!hacking && (HuntedAt(now) || Goal == GEvade && !AtHideSpot || WalksInto(c, d, now))) continue;

            // Wait for a passing merc once. Walk around one who stays.
            if (!hacking && now - _cloakWaitFrom > SpyAiK.CloakWaitSeconds && now - _cloakWaitFrom < SpyAiK.CloakAgainSeconds && now >= _cloakWaitFrom) continue;

            // Vanishing in front of a merc who is looking makes the merc search with EMF.
            if (!Cloaked && !hacking && d < SpyAiK.CloakSeenRange && now - c.PoseTime < SpyAiK.GrabMemorySeconds && c.Pose is { } pose &&
                ((Pawn.Location - pose.Position).SafeNormal() | pose.Rotation.Vector()) > 0.75f) continue;
            if (!Cloaked && !CloakRoll(now)) return false;
            // Stand still: moving this close to a merc shimmers.
            still = !hacking;
            if (still && (now - _cloakWaitFrom >= SpyAiK.CloakAgainSeconds || now < _cloakWaitFrom)) _cloakWaitFrom = now;
            return true;
        }

        return false;
    }

    /// <summary>True when standing still no longer helps: somebody hunts the spy or walks right into them.</summary>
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

    /// <summary>True when a merc sensed a moment ago is heading close to the spy.</summary>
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

    /// <summary>One roll per occasion. A practised spy thinks of the suit nearly every time.</summary>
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
