using System;
using System.Collections.Generic;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Physics.Traversal;
using PhysicsK = OpenScct.Physics.K;

namespace OpenScct.Game.AI;

// What the bots' requests need of the world: who is there to hear and to help, what an objective is called, and the ledges
// that take two spies (docs/AI.md, "What they ask for").
public sealed partial class AiWorld
{
    /// <summary>A bot marks a place for the people of its own side, as their own team pings do.</summary>
    public event Action<AiController, AiMark, FVector>? Marked;

    internal void Mark(AiController bot, AiMark mark, FVector at) => Marked?.Invoke(bot, mark, at);

    /// <summary>The nearest person of <paramref name="team"/> on his feet within <paramref name="range"/> of <paramref name="at"/>.</summary>
    internal SBasePawn? PersonNear(int team, FVector at, float range)
    {
        SBasePawn? best = null;
        float nearest = range * range;
        foreach (Person p in _people)
        {
            if (p.Team != team || p.Pawn is not { bDeleteMe: false, Health: > 0, bLyingOnGround: false } pawn) continue;
            float d = (pawn.Location - at).SizeSquared();
            if (d >= nearest) continue;
            nearest = d;
            best = pawn;
        }

        return best;
    }

    /// <summary>The objectives of the map, taken ones too.</summary>
    internal IReadOnlyList<SObjectiveTrigger> Objectives => _triggers;

    internal bool IsPerson(SBasePawn pawn)
    {
        foreach (Person p in _people)
            if (ReferenceEquals(p.Pawn, pawn)) return true;
        return false;
    }

    /// <summary>What a player would call an objective: its name, else what it is and where.</summary>
    internal string ObjectiveName(SObjectiveTrigger objective)
    {
        if (Named(objective.TriggerName)) return objective.TriggerName.Trim();
        string what = objective switch
        {
            SComputerObjectiveTrigger => "terminal",
            SBombTargetObjectiveTrigger => "bomb site",
            SDisk or SFlag => "disk",
            SFlagDropZone => "drop zone",
            _ => "objective",
        };
        // Its own place only counts when something else gives it a name.
        return PlaceName(objective.Location) is { } place && !place.EndsWith("a terminal", StringComparison.Ordinal) &&
            !place.EndsWith("a bomb site", StringComparison.Ordinal) && !place.EndsWith("the disk", StringComparison.Ordinal) &&
            !place.EndsWith("an objective", StringComparison.Ordinal) ? "the " + what + " " + place : "the " + what;
    }

    /// <summary>
    /// The bot that sees to a request, or null: free, near, and willing by its teamwork. A knocked-out or hurt mate is gone
    /// to, a merc in trouble gets another one to look. What a side's bots do about alarms and guards they settle anyway.
    /// </summary>
    internal AiController? HelperFor(AiController asker, SBasePawn pawn, AiRequest kind, object about, float now)
    {
        if (kind == AiRequest.Guarded)
        {
            AiSpyPlays plays = Teams[0].Plays;
            return ReferenceEquals(plays.Objective, about) ? plays.Helper : null;
        }

        if (kind is not (AiRequest.Down or AiRequest.Heal or AiRequest.Fire or AiRequest.Grabbed)) return null;
        bool look = kind is AiRequest.Fire or AiRequest.Grabbed;
        if (look && pawn is not SPAWNDEFENSE) return null;
        AiController? best = null;
        float bestCost = float.MaxValue;
        foreach (AiController mate in _bots)
        {
            if (mate.Team != asker.Team || ReferenceEquals(mate, asker) || mate.Teamwork < AiRequestK.AnswerTeamwork || !mate.TeamPlay.FreeToHelp(now)) continue;
            float d = (mate.Pawn!.Location - pawn.Location).Size();
            if (d > (look ? AiK.MercEngageRange : mate.TeamPlay.AskedRange) ||
                look && mate.Brain is not MercAi { Goal: MercAi.GGuard or MercAi.GErrand }) continue;
            float cost = d / MathF.Min(1.3f, mate.Teamwork);
            if (cost >= bestCost) continue;
            bestCost = cost;
            best = mate;
        }

        if (best is null) return null;
        if (look) best.HudAlert(pawn.Location);
        else best.TeamPlay.Answer(kind == AiRequest.Down ? TeamGoal.Revive : TeamGoal.Heal, pawn, now);
        return best;
    }

    // ---- ledges for two ---------------------------------------------------------------------------------------------

    /// <summary>A ledge only a boost reaches: its middle, the floor under it and the floor on top, as nodes of the spies' graph.</summary>
    internal readonly record struct BoostPlace(FVector Ledge, FVector Out, int Floor, int Top);

    private List<BoostPlace>? _boostPlaces;
    private readonly Dictionary<int, (float At, float[] Costs)> _fromTop = new();

    /// <summary>The map's ledges at boost height with floor under them and on top. Map knowledge, looked for once.</summary>
    internal IReadOnlyList<BoostPlace> BoostPlaces(SBasePawn spy)
    {
        if (_boostPlaces is { } known) return known;
        // The test asks something else of a spy who hangs from a ledge.
        if (spy.Physics != EPhysics.PHYS_Walking || MovementNatives.Driver(spy) is not { } driver) return [];
        var found = new List<BoostPlace>();
        var seen = new HashSet<(int, int)>();
        byte mask = Level.Info.GEActivationMask;
        for (int i = 0; i < driver.GEs.Count; i++)
        {
            GERecord ge = driver.GEs[i];
            FVector axis = ge.P1 - ge.P0;
            float length = axis.Size();
            if (ge.Kind != GEKind.LG || !ge.IsActive(mask) || MathF.Abs(axis.Z) >= 15f || length < 80f) continue;
            FVector normal = new FVector(-axis.Y, axis.X, 0f).SafeNormal();
            int parts = Math.Clamp((int)(length / 400f), 1, 6);
            for (int part = 0; part < parts; part++)
            {
                FVector ledge = ge.P0 + axis * ((part + 0.5f) / parts);
                FVector under = ledge - new FVector(0f, 0f, PhysicsK.GE.ShlSpotDown);
                for (int side = -1; side <= 1; side += 2)
                {
                    FVector outward = normal * side;
                    int floor = SpyNav.NearestNode(under + outward * 76f + new FVector(0f, 0f, 10f), below: 24f);
                    int top = SpyNav.NearestNode(ledge - outward * 45f + new FVector(0f, 0f, 20f), below: 45f);
                    if (floor < 0 || top < 0 || !SpyNav.Node(floor).Standing || !seen.Add((floor, top))) continue;
                    FVector f = SpyNav.Node(floor).Floor;
                    if (MathF.Abs(f.Z - under.Z) > 8f || NavFollower.Horizontal(f - under) > 130f || ((f - under) | outward) < 30f ||
                        NavFollower.Horizontal(SpyNav.Node(top).Floor - ledge) > 130f) continue;
                    // The game's own test for the move, at the helper's place under this point of the ledge.
                    FVector spot = under + outward * (spy.CollisionRadius + PhysicsK.GE.ShlSpotOut) + new FVector(0f, 0f, spy.DefaultObject.CollisionHeight);
                    if (driver.FindHoistClimbType(spy, ge, spot, outward, bIgnorePawn: true, bQuickCheckBarrier: false) == 0) continue;
                    found.Add(new BoostPlace(ledge, outward, floor, top));
                }
            }
        }

        return _boostPlaces = found;
    }

    /// <summary>
    /// The ways on from the top of a ledge, kept for a while. Null when this tick has no time left to measure them.
    /// </summary>
    internal float[]? CostsFromTop(int top)
    {
        if (_fromTop.TryGetValue(top, out var kept) && Now - kept.At is >= 0f and < AiK.BlockedEdgeSeconds) return kept.Costs;
        if (BudgetSpent) return null;
        if (_fromTop.Count >= 12) _fromTop.Clear();
        float[] costs = SpyNav.CostsFrom(top, AiRequestK.MateRange, BadLinks(spy: true), BadEdges(spy: true));
        _fromTop[top] = (Now, costs);
        return costs;
    }

    /// <summary>Sends the nearest willing bot to boost <paramref name="climber"/> up the ledge of <paramref name="place"/>; null when none can.</summary>
    internal AiController? SendBooster(AiController climber, BoostPlace place, float now)
    {
        if (climber.Pawn is not { } pawn) return null;
        var mates = new List<(AiController Bot, float Cost)>();
        foreach (AiController mate in _bots)
            if (MayBoost(mate, climber)) mates.Add((mate, (mate.Pawn!.Location - pawn.Location).Size() / MathF.Min(1.3f, mate.Teamwork)));
        mates.Sort((a, b) => a.Cost != b.Cost ? a.Cost.CompareTo(b.Cost) : a.Bot.Index.CompareTo(b.Bot.Index));
        foreach ((AiController mate, _) in mates)
            if (mate.TeamPlay.TryBoostAt(pawn, place, now)) return mate;
        return null;
    }

    internal bool BoosterAbout(AiController climber)
    {
        foreach (AiController mate in _bots)
            if (MayBoost(mate, climber)) return true;
        return false;
    }

    private static bool MayBoost(AiController mate, AiController climber) =>
        !ReferenceEquals(mate, climber) && mate.Team == 0 && climber.Pawn is { } pawn && mate.Teamwork >= AiRequestK.AnswerTeamwork &&
        mate.TeamPlay.Goal == TeamGoal.None && mate.TeamPlay.CanTakeOrder(pawn) && mate.TeamPlay.FreeToHelp(mate.World.Now) &&
        (mate.Pawn!.Location - pawn.Location).SizeSquared() < AiRequestK.BoostWalk * AiRequestK.BoostWalk;
}
