using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>
/// A shock for the other spy's sake: he is at an objective somewhere else and the merc this spy has in sight would go
/// there, or the merc is shooting at him. The freeze holds the merc up (docs/AI.md, "Two spies together").
/// </summary>
public sealed partial class SpyAi
{
    private Pawn? _helpMerc;
    private float _helpRollUntil = -100f;
    private bool _helpOk;
    private SPawnAttaque? _mateSeen;
    private int _mateHealth;
    private float _mateHitAt = -100f;

    /// <summary>Shocks begun to hold a merc up for the other spy.</summary>
    public int ShocksForMate { get; private set; }

    private void ForgetMateHelp()
    {
        _helpMerc = null;
        _mateSeen = null;
        _mateHitAt = -100f;
    }

    /// <summary>Begins the shock when there is a reason, a merc to hold up and the will to help. One roll for each merc and occasion.</summary>
    private bool ShockForMate(float now)
    {
        if (World.FreeForAll) return false;
        Mate(out SPawnAttaque? mate);
        NoteMateHit(mate, now);
        if (!CanShock(now) || AtTerminal || Pawn.CarriedFlag is not null) return false;
        // With his own objective a short run off he sees to that: two at once hold the mercs up better than a shock.
        if (ObjectiveWithin(Pawn.Location, SpyAiK.StunDashRange)) return false;
        bool attacks = MateAttacks(mate);
        bool shotAt = mate is not null && now - _mateHitAt < CoverK.HitSeconds;
        if (!attacks && !shotAt || HoldUp(mate, attacks, now) is not { } merc) return false;
        if (!ReferenceEquals(merc, _helpMerc) || now >= _helpRollUntil)
        {
            _helpMerc = merc;
            _helpRollUntil = now + CoverK.RollSeconds;
            _helpOk = Bot.Random.FRand() < CoverK.BaseChance + ((1f - CoverK.BaseChance) * Bot.Teamwork);
        }

        if (!_helpOk || CaughtByAnother(merc)) return false;
        _shockCandidate = merc;
        _shockUrgent = Faces(merc, Pawn.Location, 0.75f);
        StartShock(now);
        ShocksForMate++;
        Bot.Events.Add(now, attacks ? "shocks a merc to keep him from the other spy's objective" : "shocks a merc who shoots at the other spy");
        return true;
    }

    /// <summary>The nearest merc in sight worth a shock: any while an objective is under attack, else the one who faces the other spy.</summary>
    private SBasePawn? HoldUp(SPawnAttaque? mate, bool attacks, float now)
    {
        SBasePawn? best = null;
        float bestD = SpyAiK.ShockRange;
        FVector eye = AiSight.Eye(Pawn);
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (!c.Visible || !c.Confirmed || c.Pawn is not SBasePawn m || !Shockable(m, now) || DisabledFor(m, now) > 0.5f) continue;
            float d = (m.Location - Pawn.Location).Size();
            // A back within a step or two is better grabbed: that takes him out for good.
            if (d >= bestD || Goal == GGrab && ReferenceEquals(m, _grabTarget) && d < CoverK.GrabRange ||
                !attacks && !(mate is not null && Faces(m, mate.Location, 0.9f) && World.LineOpen(AiSight.Eye(m), mate.Location)) ||
                !World.LineOpen(eye, AiSight.Eye(m))) continue;
            best = m;
            bestD = d;
        }

        return best;
    }

    /// <summary>
    /// The other spy hacks, plants or takes something, a charge of his burns, or he carries the disk: what the alarm, the
    /// HUD and a word over the radio tell.
    /// </summary>
    private bool MateAttacks(SPawnAttaque? mate)
    {
        // A charge burns on after the one who planted it is dead.
        if (World.ObjectiveUnderAttack()) return true;
        if (mate is null) return false;
        if (mate.CarriedFlag is not null) return true;
        foreach (AiController bot in World.Bots)
        {
            if (ReferenceEquals(bot.Pawn, mate))
                return Difficulty.Teamwork > SpyPlayK.ListenTeamwork && bot.Brain is SpyAi { AtTerminal: true, Goal: GHack or GObjective };
        }

        // A person: he stands at the thing he is after.
        return World.HumanIntent(0) is { } his && (his.Location - mate.Location).SizeSquared() < CoverK.HumanAtIt * CoverK.HumanAtIt;
    }

    /// <summary>The other spy's health bar went down.</summary>
    private void NoteMateHit(SPawnAttaque? mate, float now)
    {
        if (mate is not null && ReferenceEquals(mate, _mateSeen) && mate.Health < _mateHealth) _mateHitAt = now;
        _mateSeen = mate;
        _mateHealth = mate?.Health ?? 0;
    }
}

/// <summary>Constants of the shocks for the other spy (play choices).</summary>
public static class CoverK
{
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: chance of the shock without any teamwork; full teamwork always takes it")]
    public const float BaseChance = 0.35f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds the choice for one merc stands")]
    public const float RollSeconds = 8f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds after a hit the other spy still counts as shot at")]
    public const float HitSeconds = 1.5f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: from nearer the grab under way is finished (uu)")]
    public const float GrabRange = 350f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a person this near the objective he goes for is at it (uu)")]
    public const float HumanAtIt = 250f;
}
