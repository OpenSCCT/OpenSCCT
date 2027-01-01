using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>What a spy bot's evasion did on one tick (diagnostics and tests).</summary>
public enum SpyEvasionAct : byte
{
    None,

    /// <summary>Moved crouched at the slow speed, below the tracker's limit (88.5 uu/s unarmed, 61.5 armed).</summary>
    Creep,

    /// <summary>Stood still because a merc that could be tracking looked this way.</summary>
    Freeze,
}

/// <summary>
/// How a spy stays below the motion tracker's 150 uu/s (spec/equipment/motion-tracking.md). Only the slow crouch does:
/// slow standing is 169. The bot cannot know a merc's vision mode, so it assumes the tracker is on.
/// </summary>
public sealed class SpyEvasion
{
    private readonly AiController _bot;
    private float _holdDrawUntil = -1f;
    private bool _holding;

    public SpyEvasion(AiController bot)
    {
        _bot = bot ?? throw new ArgumentNullException(nameof(bot));
    }

    /// <summary>What the last tick did.</summary>
    public SpyEvasionAct Last { get; private set; }

    private float _freezeFrom = -1f;
    private float _freezeLast = -100f;
    private float _freezeBlockedUntil = -100f;

    /// <summary>Gun draws made with the long press.</summary>
    public int HoldDraws { get; private set; }

    /// <summary>Until this time draws stay a quick tap, because a close merc leaves no time for 0.5 s.</summary>
    public float QuickDrawUntil { get; set; } = -1f;

    /// <summary>The tracker's range as the bot plays it: 2600, the spy's radius and a margin.</summary>
    [Provenance(ProvenanceKind.Decoded, "SMotionTrackingVision MaxDetectedDistance 2600 + CollisionRadius (GetActors)")]
    public static float TrackedRange(SBasePawn spy, AiDifficulty difficulty)
    {
        ArgumentNullException.ThrowIfNull(spy);
        ArgumentNullException.ThrowIfNull(difficulty);
        return 2600f + spy.CollisionRadius + EvasionK.RangeMargin * difficulty.Stealth;
    }

    /// <summary>True when a remembered merc could track the bot now: in range, with an open line.</summary>
    public bool Threatened(SBasePawn spy, out bool looking)
    {
        ArgumentNullException.ThrowIfNull(spy);
        looking = false;
        AiDifficulty d = _bot.Difficulty;
        float range = TrackedRange(spy, d);
        float sure = EvasionK.MinConfidence + (1f - d.Stealth) * 0.4f;
        bool threat = false;
        foreach (AiContact c in _bot.Memory.Contacts)
        {
            if (c.Pawn is not SPAWNDEFENSE || c.Confidence < sure && !c.Visible ||
                _bot.Brain is SpyAi spyBrain && spyBrain.DisabledFor(c.Pawn, _bot.World.Now) > 0f)
            {
                continue;
            }

            FVector at = c.Position;
            float dist = (at - spy.Location).Size();
            if (dist > range || !_bot.World.LineOpen(at, spy.Location))
            {
                continue;
            }

            threat = true;
            if (c.BodyVisible && c.Pose is { } pose && dist < EvasionK.FreezeRange * d.Stealth + 400f)
            {
                FVector toSpy = spy.Location - at;
                float len = toSpy.Size();
                FRotator view = pose.Rotation;
                if (len < 1f || (toSpy | view.Vector()) / len > EvasionK.FacingCos)
                {
                    looking = true;
                }
            }
        }

        return threat;
    }

    /// <summary>Adjusts the plan under threat: a slow crouch, a silent draw, or standing still.</summary>
    public void Apply(ref AiPlan plan, float now)
    {
        Last = SpyEvasionAct.None;
        if (_bot.Pawn is not SBasePawn spy || _bot.Difficulty.Stealth < EvasionK.MinStealth)
        {
            _holding = false;
            return;
        }

        bool threat = Threatened(spy, out bool looking);
        HoldDraw(ref plan, spy, threat, now);
        if (!threat || !plan.Keys.Moving || plan.Keys.bRoll != 0 || plan.Keys.Command1 == AiCommand.Jump || plan.Keys.Command2 == AiCommand.Jump ||
            plan.Crouched == false || spy.Physics != EPhysics.PHYS_Walking)
        {
            return;
        }

        // Just hurt: running beats creeping.
        if (_bot.World.Now - _bot.HurtAt < 2f || _bot.Brain is SpyAi { Hunted: true })
        {
            return;
        }

        // A merc who can already see the spy in the light does not need the tracker. Keep moving.
        if (Lit(spy)) return;

        // Freeze for 6 s at most, or a merc who keeps looking would hold the spy forever.
        float at = _bot.World.Now;
        if (looking && _bot.Difficulty.Stealth >= EvasionK.FreezeStealth && at >= _freezeBlockedUntil)
        {
            if (_freezeFrom < 0f || at - _freezeLast > 0.5f)
            {
                _freezeFrom = at;
            }

            _freezeLast = at;
            if (at - _freezeFrom > EvasionK.FreezeMaxSeconds)
            {
                _freezeFrom = -1f;
                _freezeBlockedUntil = at + 4f;
            }
        }

        if (looking && _bot.Difficulty.Stealth >= EvasionK.FreezeStealth && at >= _freezeBlockedUntil)
        {
            plan.Keys.BT_Up = 0;
            plan.Keys.BT_Down = 0;
            plan.Keys.BT_Left = 0;
            plan.Keys.BT_Right = 0;
            Last = SpyEvasionAct.Freeze;
            return;
        }

        plan.Keys.FastSpeed = false;
        plan.Crouched = true;
        Last = SpyEvasionAct.Creep;
    }

    /// <summary>True when a remembered merc would see the spy in the light, where the tracker adds nothing.</summary>
    private bool Lit(SBasePawn spy)
    {
        foreach (AiContact c in _bot.Memory.Contacts)
        {
            if (c.Pawn is not SPAWNDEFENSE)
            {
                continue;
            }

            FVector at = c.BelievedEye;
            if (_bot.World.LightOn(spy, at) > EvasionK.LitLevel)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Draws with a press of over half a second, so that there is no laser.</summary>
    [Provenance(ProvenanceKind.Decoded, "spy-shocker.md rule 1: a 0.5 s hold draws without the laser")]
    private void HoldDraw(ref AiPlan plan, SBasePawn spy, bool threat, float now)
    {
        if (_holding)
        {
            if (now < _holdDrawUntil && spy.WeaponLoaded == 0)
            {
                plan.Keys.bFireMode = 1;
                return;
            }

            _holding = false;
            plan.Keys.bFireMode = 0;
            return;
        }

        if (plan.Keys.bFireMode != 0 && spy.WeaponLoaded == 0 && now >= QuickDrawUntil &&
            (threat || _bot.Difficulty.Stealth >= EvasionK.FreezeStealth))
        {
            _holding = true;
            _holdDrawUntil = now + EvasionK.HoldDrawSeconds;
            HoldDraws++;
        }
    }
}

/// <summary>Tuning of the spy bots' evasion. These are bot choices, not game values.</summary>
public static class EvasionK
{
    /// <summary>Extra distance a fully stealthy bot keeps from a merc's tracker (uu).</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a margin for the merc's own movement between two scans")]
    public const float RangeMargin = 150f;

    /// <summary>Lowest confidence of a remembered merc that counts. Careless bots add up to 0.4.</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float MinConfidence = 0.25f;

    /// <summary>Stealth below which a bot does not evade (the Easy preset).</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: Easy (stealth 0.2) plays carelessly")]
    public const float MinStealth = 0.3f;

    /// <summary>Stealth from which a bot freezes when looked at and draws with the long press (Hard, Expert).</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: Hard (0.85) and Expert (1.0)")]
    public const float FreezeStealth = 0.8f;

    /// <summary>Longest freeze (s). The spy then creeps for 4 s before it may freeze again.</summary>
    public const float FreezeMaxSeconds = 6f;

    /// <summary>Distance within which a merc looking makes the bot freeze (uu, times stealth, plus 400).</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice")]
    public const float FreezeRange = 1600f;

    /// <summary>Cosine of the angle within which a merc counts as looking at the spy (about 50 degrees).</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: about the merc's half FOV")]
    public const float FacingCos = 0.64f;

    /// <summary>Light above which a bot does not creep. The same level the hiding choice calls dark.</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: SpyAi hides below 0.25")]
    public const float LitLevel = 0.25f;

    /// <summary>Length of the long press (s). More than the draw's 0.5 s hold.</summary>
    [Provenance(ProvenanceKind.Decoded, "SPlayerController fire-mode PlayerTick: fDateFireMode = now + 0.5, held past it draws without the laser")]
    public const float HoldDrawSeconds = 0.55f;
}
