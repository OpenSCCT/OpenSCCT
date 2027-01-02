using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>
/// Timing for a spy who is told where the mercs are: which terminal no merc reaches in time, and when to leave one
/// (docs/AI.md, "What the spies are told").
/// </summary>
public sealed partial class SpyAi
{
    private readonly Dictionary<Pawn, (float Seconds, float At, bool Coming)> _shotIn = new(ReferenceEqualityComparer.Instance);

    /// <summary>Seconds until this merc could shoot a spy at <paramref name="objective"/>.</summary>
    private float SecondsToShot(AiWorld.MercPlace place, Actor objective, FVector body, float now)
    {
        float walk = World.WalkToShot(objective, body) is { } walks && place.Node >= 0 ? MathF.Min(walks[place.Node], 9000f)
            : ((ViewOf(place).At - body).Size() * 1.35f) - SpyAiK.ShootRange;
        return DisabledFor(place.Merc, now) + (SvmMath.Max(0f, walk) / SpyAiK.MercPace);
    }

    /// <summary>Seconds a spy could use <paramref name="objective"/> before any merc has a shot, if all of them went there now.</summary>
    private float UndisturbedAt(Actor objective, FVector floor, float now)
    {
        float least = float.MaxValue;
        FVector body = floor + new FVector(0f, 0f, AiK.StandingHeight);
        foreach (AiWorld.MercPlace place in Mercs) least = MathF.Min(least, SecondsToShot(place, objective, body, now));
        return least;
    }

    /// <summary>Extra way cost (uu) of a terminal for the part of its hack that the mercs would not allow.</summary>
    private float WindowCost(SComputerObjectiveTrigger terminal, FVector floor, float way, float now)
    {
        if (!KnowsMercs || Mercs.Count == 0) return 0f;
        float needs = SvmMath.Max(1f, HackSecondsLeft(terminal));
        float gets = SvmMath.Min(needs, UndisturbedAt(terminal, floor, now) + 0.5f);
        // The mercs will have moved by the time a spy arrives from far away.
        return SpyAiK.WindowCost * (1f - (gets / needs)) * SvmMath.Clamp(1.2f - (way / (SpyAiK.SpyPace * 15f)), 0.3f, 1f);
    }

    /// <summary>
    /// <see cref="SecondsToStop"/> for a spy who knows where the mercs are. True when the hack ends before a merc could kill
    /// the spy, or when no merc has a shot soon.
    /// </summary>
    private bool StaysAtHack(SComputerObjectiveTrigger terminal, float left, float now, bool hurt, out bool aware)
    {
        float health = SvmMath.Clamp(Pawn.Health / 100f, 0f, 1f);
        float kill = SpyAiK.KillSeconds + (SpyAiK.KillHealthSeconds * health);
        FVector body = AiSight.BodyCenter(Pawn);
        _hackThreat = null;
        aware = hurt;
        float soonest = float.MaxValue;
        bool finishes = !hurt || left <= kill;
        bool leaves = hurt && left > kill;
        foreach (AiWorld.MercPlace place in Mercs)
        {
            SPAWNDEFENSE merc = place.Merc;
            MercView view = ViewOf(place);
            float away = DisabledFor(merc, now), d = (view.At - Pawn.Location).Size();
            bool line = d < SpyAiK.SeenHackingRange && World.LineOpen(view.Eye, body);
            bool sees = line && away <= 0f && view.Faces(Pawn.Location, 0.6f) && (!SuitHidesFrom(view.Eye) || WatchedInEmf());
            float t = line ? away : SecondsToShot(place, terminal, body, now);
            (float was, float at, bool coming) = _shotIn.GetValueOrDefault(merc, (t, now, false));
            if (now - at > 0.3f || now < at)
            {
                coming = t < was - (0.3f * (now - at));
                _shotIn[merc] = (t, now, coming);
            }
            else if (!_shotIn.ContainsKey(merc)) _shotIn[merc] = (t, now, false);

            aware |= sees;
            float dies = t + (kill * (sees ? 1f + (d / 2500f) : 0.8f)) + (sees || coming ? 0f : 1.5f) + (line && !sees ? SpyAiK.TurnSeconds * 0.5f : 0f);
            if (dies < soonest)
            {
                soonest = dies;
                _hackThreat = merc;
            }

            finishes &= left <= dies * _hackJudgement;
            leaves |= t + (sees || coming ? 0f : 0.8f) < SpyAiK.LeaveAtSeconds * (1f - (0.4f * Nerve));
        }

        return finishes || !leaves;
    }

    private protected override bool SeesDangerComing => KnowsMercs;
}
