using System;
using OpenScct.Core;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>Adjusts a merc to the clock. Ahead on it the merc guards closer, behind it hunts more.</summary>
public sealed partial class MercAi
{
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a spy this near is backed away from on the last life (300 before)")]
    private const float LastLifeBackOff = 420f;

    /// <summary>How much the state of the match matters to this merc, 0 to 1.</summary>
    private float Awareness => (int)Difficulty.Skill / 3f;

    /// <summary>Above 0 the mercs are losing on the clock. Scaled by <see cref="Awareness"/>.</summary>
    private float Pressure => World.Match.Urgency(1) * Awareness;

    /// <summary>How much there is to hold when ahead on the clock, 0 to 1.</summary>
    private float Holding => SvmMath.Clamp(-Pressure, 0f, 1f);

    /// <summary>How much there is to win back when behind, 0 to 1.</summary>
    private float Hunting => SvmMath.Clamp(Pressure, 0f, 1f);

    /// <summary>True on the last life, for a merc who takes it into account.</summary>
    private bool LastLife => Awareness > 0.3f && AiMatchState.LivesOf(Pc) == 1;

    /// <summary>True when a spy the merc only heard of is too far from its objectives to chase.</summary>
    private bool TooFarToChase(AiContact contact, float now)
    {
        // A merc focused on objectives stays near them whatever the clock says.
        float homebound = SvmMath.Clamp(Holding + (.5f * Traits.Lean(AiTrait.Objective)), 0f, 1f);
        if (homebound < 0.25f || contact.Visible || now - Bot.HurtAt < 3f || (contact.Position - Pawn.Location).Size() < AiK.MercOwnGround) return false;
        RefreshSector(now);
        float reach = SvmMath.Lerp(3000f, 1500f, homebound) * (1f + (.5f * Traits.Lean(AiTrait.Hunting)));
        foreach (SBase.SObjectiveTrigger t in _sector)
        {
            if ((t.Location - contact.Position).Size() < reach) return false;
        }

        return _sector.Count > 0;
    }

    // ---- traits ----------------------------------------------------------------------------------------------

    /// <summary>How long a hit counts as being under fire (s).</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: how long a hit shakes a merc's aim")]
    private const float ComposureSeconds = 1.5f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a merc more careful than this does not charge a spy")]
    private const float NoChargeCaution = 0.6f;

    /// <summary>Factor on the aim error under fire: 0.7 for a calm merc, 2 for one who panics.</summary>
    internal float UnderFireSpread => Traits.Lean(AiTrait.Composure) is < 0f and var shaky ? 1f - shaky : 1f - (.3f * Traits.Lean(AiTrait.Composure));

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the distance the hardest presser closes to, and one who only leans that way (uu)")]
    private const float PressNearest = 320f, PressFarthest = 1400f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the distance the most careful merc keeps from a spy he fights (uu)")]
    private const float KeepOffFarthest = 900f;

    /// <summary>How hard the merc attacks in a fight, -1 to 1. 0 when neither trait is set.</summary>
    internal float Press => SvmMath.Clamp(Traits.Lean(AiTrait.Aggression) - Traits.Lean(AiTrait.Caution), -1f, 1f);

    /// <summary>Factors on bursts, the pauses between them and melee strikes.</summary>
    internal float FightBurst => 1f + (.5f * Traits.Lean(AiTrait.Aggression));

    internal float FightPause => 1f - (.4f * Press);

    internal float FightMelee => 1f + (.6f * Press);

    /// <summary>Aggressive mercs close in while firing and careful ones step back. True if it moved.</summary>
    private bool Presses(AiContact c, float range, ref AiPlan plan)
    {
        float press = Press;
        if (press > 0f && !LastLife && range > SvmMath.Lerp(PressFarthest, PressNearest, press))
        {
            if (!OpenStep(Pc.Rotation.Yaw, 90f)) return false;
            plan.Keys.BT_Up = 1;
            return true;
        }

        if (press >= 0f || !c.BodyVisible || range <= MercAiK.PointBlank || range >= SvmMath.Lerp(AiK.EngageBackOff, KeepOffFarthest, -press) ||
            !OpenStep(Pc.Rotation.Yaw + 32768, 90f)) return false;
        plan.Keys.BT_Down = 1;
        return true;
    }

    /// <summary>True when the merc uses goggles at all.</summary>
    private bool LikesVision => Traits[AiTrait.Vision] != 0;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the least share of the guard's looks at a dark post that are through the motion tracker")]
    private const float GuardMotionLeast = .12f, GuardMotionMost = .8f;

    private SimRandom? _visionRandom;

    /// <summary>Share of dark posts watched through the motion tracker instead of the torch.</summary>
    internal float GuardMotionShare
    {
        get
        {
            if (!LikesVision) return 0f;
            float likes = Traits.Factor(AiTrait.Vision), gadgets = SvmMath.Min(1f, Difficulty.GadgetUse);
            return SvmMath.Min(GuardMotionMost, SvmMath.Max(GuardMotionLeast, (1f - gadgets) * gadgets) * likes * likes);
        }
    }

    /// <summary>Picks the torch or the motion tracker for the next post, if either.</summary>
    private void RollGuardLight()
    {
        _guardTorch = Bot.Random.FRand() < Difficulty.GadgetUse;
        _guardMotion = !_guardTorch && Bot.Random.FRand() < Difficulty.GadgetUse * Traits.Factor(AiTrait.Vision);
        if (!_guardTorch) return;
        // Give some of the torch's posts to the tracker, up to its share.
        float gadgets = SvmMath.Min(1f, Difficulty.GadgetUse);
        float still = GuardMotionShare - ((1f - gadgets) * SvmMath.Min(1f, gadgets * Traits.Factor(AiTrait.Vision)));
        if (still <= 0f || (_visionRandom ??= World.Level.World.CreateRandom(1000 + Bot.Index, 83)).FRand() >= still / gadgets) return;
        _guardTorch = false;
        _guardMotion = true;
    }

    /// <summary>Factor on the length of stops. A wanderer hardly stops.</summary>
    internal float HoldFactor => Traits.Factor(AiTrait.Holding) * SvmMath.Min(1f, Traits.Factor(AiTrait.Holding));

    /// <summary>What the merc's traits add to chasing a lost spy or an unidentified noise.</summary>
    internal float ChaseLean(AiContact lost) => .35f * Traits.Lean(AiTrait.Hunting) - .2f * Traits.Lean(AiTrait.Caution) +
        (lost.Source is AiContactSource.Heard or AiContactSource.Told or AiContactSource.Sign ? .3f * Traits.Lean(AiTrait.Curiosity) : 0f);
}
