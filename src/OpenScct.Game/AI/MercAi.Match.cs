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
        if (Holding < 0.25f || contact.Visible || now - Bot.HurtAt < 3f || (contact.Position - Pawn.Location).Size() < AiK.MercOwnGround) return false;
        RefreshSector(now);
        float reach = SvmMath.Lerp(3000f, 1500f, Holding);
        foreach (SBase.SObjectiveTrigger t in _sector)
        {
            if ((t.Location - contact.Position).Size() < reach) return false;
        }

        return _sector.Count > 0;
    }
}
