using System;
using OpenScct.Core;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>
/// The merc and the state of the match, as the scoreboard and the HUD show it to him: ahead on the clock he holds
/// tighter near what is left, behind he hunts more, and on his last life he keeps his distance. A better merc weighs it more.
/// </summary>
public sealed partial class MercAi
{
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a spy this near is backed away from on the last life (300 before)")]
    private const float LastLifeBackOff = 420f;

    /// <summary>How much this merc makes of the state of the match, 0 to 1.</summary>
    private float Awareness => (int)Difficulty.Skill / 3f;

    /// <summary>Above 0 the mercs are losing on the clock, below 0 they are winning, weighed by <see cref="Awareness"/>.</summary>
    private float Pressure => World.Match.Urgency(1) * Awareness;

    /// <summary>0 to 1: how much there is to hold, ahead on the clock.</summary>
    private float Holding => SvmMath.Clamp(-Pressure, 0f, 1f);

    /// <summary>0 to 1: how much there is to win back.</summary>
    private float Hunting => SvmMath.Clamp(Pressure, 0f, 1f);

    /// <summary>The scoreboard shows him one life: a merc who minds that takes no needless risk.</summary>
    private bool LastLife => Awareness > 0.3f && AiMatchState.LivesOf(Pc) == 1;

    /// <summary>
    /// Ahead on the clock a spy he only heard of, away from what he defends, can come to him: chasing him opens the
    /// objective. How far from his objectives he still goes, by how far ahead he is.
    /// </summary>
    private bool TooFarToChase(AiContact contact, float now)
    {
        // One whose mind is on the objectives keeps to them whatever the clock says.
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

    /// <summary>What being under fire does to his aim: nothing by default, twice the error for one who panics.</summary>
    internal float UnderFireSpread => Traits.Lean(AiTrait.Composure) is < 0f and var shaky ? 1f - shaky : 1f - (.3f * Traits.Lean(AiTrait.Composure));

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the distance the hardest presser closes to, and one who only leans that way (uu)")]
    private const float PressNearest = 320f, PressFarthest = 1400f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the distance the most careful merc keeps from a spy he fights (uu)")]
    private const float KeepOffFarthest = 900f;

    /// <summary>-1 to 1: how hard he goes at a spy in a fight. 0 where neither trait is set.</summary>
    internal float Press => SvmMath.Clamp(Traits.Lean(AiTrait.Aggression) - Traits.Lean(AiTrait.Caution), -1f, 1f);

    /// <summary>His bursts, the pauses between them and his strikes, against the usual ones.</summary>
    internal float FightBurst => 1f + (.5f * Traits.Lean(AiTrait.Aggression));

    internal float FightPause => 1f - (.4f * Press);

    internal float FightMelee => 1f + (.6f * Press);

    /// <summary>
    /// In a fight a hard presser closes in on the spy while he fires, and a careful merc gives ground before the spy is
    /// near. True when that decides his step.
    /// </summary>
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

    /// <summary>He uses his goggles at all.</summary>
    private bool LikesVision => Traits[AiTrait.Vision] != 0;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the least share of the guard's looks at a dark post that are through the motion tracker")]
    private const float GuardMotionLeast = .12f, GuardMotionMost = .8f;

    private SimRandom? _visionRandom;

    /// <summary>
    /// The share of his dark posts he watches through the motion tracker. Gadget use alone gave the torch every one of
    /// them for an Expert.
    /// </summary>
    internal float GuardMotionShare
    {
        get
        {
            if (!LikesVision) return 0f;
            float likes = Traits.Factor(AiTrait.Vision), gadgets = SvmMath.Min(1f, Difficulty.GadgetUse);
            return SvmMath.Min(GuardMotionMost, SvmMath.Max(GuardMotionLeast, (1f - gadgets) * gadgets) * likes * likes);
        }
    }

    /// <summary>The torch or the motion tracker for the next post, if either.</summary>
    private void RollGuardLight()
    {
        _guardTorch = Bot.Random.FRand() < Difficulty.GadgetUse;
        _guardMotion = !_guardTorch && Bot.Random.FRand() < Difficulty.GadgetUse * Traits.Factor(AiTrait.Vision);
        if (!_guardTorch) return;
        // Some of the posts the torch would have had go to the tracker, up to its share.
        float gadgets = SvmMath.Min(1f, Difficulty.GadgetUse);
        float still = GuardMotionShare - ((1f - gadgets) * SvmMath.Min(1f, gadgets * Traits.Factor(AiTrait.Vision)));
        if (still <= 0f || (_visionRandom ??= World.Level.World.CreateRandom(1000 + Bot.Index, 83)).FRand() >= still / gadgets) return;
        _guardTorch = false;
        _guardMotion = true;
    }

    /// <summary>How long he stays at a place: a wanderer hardly stops.</summary>
    internal float HoldFactor => Traits.Factor(AiTrait.Holding) * SvmMath.Min(1f, Traits.Factor(AiTrait.Holding));

    /// <summary>What his own traits add to going after a spy he has lost, or to a noise nobody has put a face to.</summary>
    internal float ChaseLean(AiContact lost) => .35f * Traits.Lean(AiTrait.Hunting) - .2f * Traits.Lean(AiTrait.Caution) +
        (lost.Source is AiContactSource.Heard or AiContactSource.Told or AiContactSource.Sign ? .3f * Traits.Lean(AiTrait.Curiosity) : 0f);
}
