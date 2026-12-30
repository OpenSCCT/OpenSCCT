using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>
/// The flare launcher: a dark place the merc has to look at (a search, a hacked terminal, a way in to his post) gets a
/// flare. It burns for 20 s and lights 650 uu round it (<see cref="AiLightField.Flares"/>), so a spy there shows to
/// every merc, and it lights nobody but whoever is there, unlike the torch, which gives the merc away.
/// </summary>
public sealed partial class MercAi
{
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: darker than this a flare is worth it (the torch goes on below 0.15)")]
    private const float FlareDark = 0.18f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: nearer the flare would light the merc himself; farther the arc is a guess")]
    private const float FlareNear = 380f, FlareFar = 1500f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds between looks for a dark place, after a passed-up one, and after a throw")]
    private const float FlareLookSeconds = 0.7f, FlarePassSeconds = 6f, FlareAgainSeconds = 7f, FlareGuardSeconds = 25f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the least chance of a throw at a dark place he is searching")]
    private const float FlareLeastChance = 0.6f;

    /// <summary>
    /// The chance that he throws at a dark place he could throw at: never below <see cref="FlareLeastChance"/> by skill
    /// alone. Gadget use set by hand runs from hardly ever over the usual to always.
    /// </summary>
    internal float FlareChance => Traits[AiTrait.Gadgets] is { } set
        ? set < AiTraits.Middle ? SvmMath.Lerp(.02f, FlareLeastChance, set / (float)AiTraits.Middle)
            : SvmMath.Lerp(FlareLeastChance, 1f, (set - AiTraits.Middle) / (float)AiTraits.Middle)
        : MathF.Max(FlareLeastChance, Bot.Utility);

    private int _flarePhase;
    private float _flarePhaseAt = -100f, _flareNext = -100f, _flareGuardNext = -100f;
    private FVector _flareSpot;
    private FRotator _flareAim;
    private SGadFlareLauncher? _flareLauncher;
    private int _flareCharge;

    /// <summary>Flares thrown, and where the last one was meant to land (diagnostics).</summary>
    public int FlaresThrown { get; private set; }

    internal FVector FlareSpot => _flareSpot;

    /// <summary>True while the throw has this tick's keys.</summary>
    private bool Flare(float now, ref AiPlan plan)
    {
        if (_flarePhase == 0)
        {
            if (now < _flareNext || Goal is not (GGuard or GRespond or GInvestigate or GAlarm) || _target is not null || _trapApproach || OpeningWay ||
                !Difficulty.UsesGadgets || Pc.bBinocularVision || now - Bot.HurtAt < 1.5f) return false;
            _flareNext = now + FlareLookSeconds;
            int slot = GadgetSlot<SGadFlareLauncher>(out SGadFlareLauncher? launcher);
            if (slot < 0 || launcher is not { Charge: not 0 } || now - launcher.LastUsed < launcher.RefireRate || !GrenadeWeaponReady() ||
                !DarkPlace(now, out FVector spot) || !FlareAim(spot, launcher, out _)) return false;
            // Only a place he can throw at counts for the pause between two looks from a post.
            if (Goal == GGuard) _flareGuardNext = now + FlareGuardSeconds * Bot.Personality.Tempo;
            if (Bot.Random.FRand() >= FlareChance * GadgetShare)
            {
                _flareNext = now + FlarePassSeconds;
                return false;
            }

            _flareSpot = spot;
            _flareLauncher = launcher;
            _flareCharge = launcher.Charge;
            _flarePhase = 1;
            _flarePhaseAt = now;
            if (!ReferenceEquals(Pawn.SelectedGadget, launcher)) plan.Keys.Press(AiCommand.SelectGadget, slot);
        }

        if (_flarePhase == 1 && (_target is not null || Goal is not (GGuard or GRespond or GInvestigate or GAlarm) || now - _flarePhaseAt > 2f ||
            !FlareAim(_flareSpot, _flareLauncher!, out _flareAim)))
        {
            _flarePhase = 0;
            _flareNext = now + FlareLookSeconds;
            return false;
        }

        // He stands for the throw, the view on the arc.
        plan.Keys.BT_Up = plan.Keys.BT_Down = plan.Keys.BT_Left = plan.Keys.BT_Right = 0;
        plan.MoveYaw = null;
        plan.Yaw = _flareAim.Yaw;
        plan.Pitch = _flareAim.Pitch;
        plan.Tolerance = 65536;
        switch (_flarePhase)
        {
            case 1:
                if (now - _flarePhaseAt < 0.3f || !ReferenceEquals(Pawn.SelectedGadget, _flareLauncher) || !GrenadeWeaponReady() ||
                    NavFollower.YawError(Pc.Rotation.Yaw & 0xffff, _flareAim.Yaw & 0xffff) > 700 ||
                    NavFollower.YawError(Pc.Rotation.Pitch & 0xffff, _flareAim.Pitch & 0xffff) > 700 ||
                    NavFollower.Horizontal(Pawn.Velocity) > 5f) return true;
                plan.Keys.Press(AiCommand.AltFire);
                plan.Keys.bAltFire = 1;
                _flarePhase = 2;
                _flarePhaseAt = now;
                return true;
            case 2:
                // Released within 0.25 s, as a frag: a full-strength throw.
                if (now - _flarePhaseAt < 0.1f)
                {
                    plan.Keys.bAltFire = 1;
                    return true;
                }

                _flarePhase = 3;
                return true;
            default:
                if (_flareLauncher!.Charge != _flareCharge)
                {
                    FlaresThrown++;
                    _flarePhase = 0;
                    _flareNext = now + FlareAgainSeconds;
                    return false;
                }

                if (now - _flarePhaseAt <= 1.5f) return true;
                _flarePhase = 0;
                _flareNext = now + FlarePassSeconds;
                return false;
        }
    }

    /// <summary>The dark floor he is about to look at, with an open line to it and no flare on the way there.</summary>
    private bool DarkPlace(float now, out FVector spot)
    {
        spot = default;
        switch (Goal)
        {
            case GRespond:
                if (Answered is not { } terminal || !UseSpot(terminal, out spot, out _)) return false;
                break;
            case GAlarm:
                spot = _alarmStage == AlarmStage.Search ? _searchFloor : _alarmFloor;
                break;
            case GInvestigate:
                // A shape in view is being looked at already: light on it makes out who it is.
                spot = _investigating is { Visible: true } shape ? shape.Position : _investigating is not null ? _searchFloor : _investigate;
                break;
            default:
                if (!_postReached || now < _flareGuardNext || (_watchYaw >= 0 && now >= _scopeFrom && now < _scopeTo)) return false;
                if (_watchYaws.Count == 0) return false;
                FVector eye = AiSight.Eye(Pawn);
                FVector along = new FRotator(0, _watchYaws[_watchIndex % _watchYaws.Count], 0).Vector();
                spot = Feet + along * (World.LineOpen(eye, eye + along * 1000f) ? 900f : 600f);
                _flareGuardNext = now + 3f;
                break;
        }

        int node = Follower.Graph.NearestNode(spot + new FVector(0f, 0f, 60f), 0f, 300f);
        if (node < 0) return false;
        spot = Follower.Graph.Node(node).Floor + new FVector(0f, 0f, 8f);
        float range = (spot - Feet).Size();
        if (range < FlareNear || range > FlareFar || World.LightAround(spot) >= FlareDark ||
            !World.LineOpen(AiSight.Eye(Pawn), spot + new FVector(0f, 0f, 30f))) return false;
        foreach (SProjFlare flying in World.Level.DynamicActors<SProjFlare>())
        {
            if (!flying.bDeleteMe) return false;
        }

        return true;
    }

    private bool FlareAim(FVector target, SGadFlareLauncher launcher, out FRotator aim) =>
        LobAim(target, launcher.ProjectileDefaults, out aim);
}
