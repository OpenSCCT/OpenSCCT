using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

// What the people on a bot's side are about to do, read from what the radar and the screen show teammates (docs/AI.md,
// "Playing with people"). Bots share the objectives with them as they do among themselves.
public sealed partial class AiWorld
{
    private const float HumanLookSeconds = 0.25f;

    /// <summary>Distances at which a person may be heading for an objective, is at it, and is using it (uu).</summary>
    private const float HumanHeadsFor = 2500f, HumanNear = 500f, HumanAtIt = 250f;

    /// <summary>Closing speed that counts as heading for it (uu/s).</summary>
    private const float HumanApproachSpeed = 100f;

    /// <summary>How long the sign must last before it is believed, and how long the belief outlasts it (s).</summary>
    private const float HumanSureSeconds = 1.5f, HumanIntentSeconds = 4f;

    /// <summary>A merc player this close to a hacked terminal is assumed to answer the alarm (uu).</summary>
    private const float HumanAnswersAlarm = 900f;

    private sealed class Person(SPlayerController controller)
    {
        public readonly SPlayerController Controller = controller;
        public readonly Dictionary<SObjectiveTrigger, (float Distance, float Signs)> Signs = new(ReferenceEqualityComparer.Instance);
        public SBasePawn? Pawn;
        public int Team;
        public bool Listens;
        public SObjectiveTrigger? Objective;
        public float Until;
        public float SeenAt;
    }

    private readonly List<Person> _people = new();
    private readonly List<SObjectiveTrigger> _triggers = new();
    private float _peopleAt = -100f;
    private float _triggersAt = -100f;

    /// <summary>What a person on <paramref name="team"/> is heading for or doing, or null.</summary>
    public SObjectiveTrigger? HumanIntent(int team)
    {
        foreach (Person p in _people)
            if (p.Team == team && p.Objective is { } objective) return objective;
        return null;
    }

    /// <summary>True while a person on <paramref name="team"/> handles <paramref name="actor"/>.</summary>
    public bool IsHumanTarget(Actor actor, int team)
    {
        foreach (Person p in _people)
            if (p.Team == team && ReferenceEquals(p.Objective, actor)) return true;
        return false;
    }

    /// <summary>True when a person on <paramref name="team"/>, dead or alive, can read a bot's words.</summary>
    public bool HumanListens(int team)
    {
        foreach (Person p in _people)
            if (p.Team == team && p.Listens) return true;
        return false;
    }

    /// <summary>True when an enemy person taps <paramref name="bot"/>. The bot itself never learns this.</summary>
    internal bool IsTapped(AiController bot)
    {
        if (FreeForAll) return false;
        foreach (Person p in _people)
            if (p.Listens && p.Team != (bot.Team & 1) && !p.Controller.bDeleteMe && p.Controller.ReadsHackedComms(bot.Controller)) return true;
        return false;
    }

    private SBasePawn? HumanAnswering(SObjectiveTrigger objective, int team)
    {
        foreach (Person p in _people)
            if (p.Team == team && ReferenceEquals(p.Objective, objective)) return p.Pawn;
        return null;
    }

    /// <summary>A person's mark. An enemy they can see there is reported like a callout.</summary>
    public bool HumanReport(SPlayerController player, int team, FVector eye, FVector at)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (FreeForAll || team is < 0 or > 1) return false;
        bool any = false;
        foreach (SBasePawn enemy in Level.DynamicActors<SBasePawn>())
        {
            if (enemy.bDeleteMe || AiMemory.IsDead(enemy) || (enemy is SPAWNDEFENSE ? 1 : 0) == team ||
                (enemy.Location - at).SizeSquared() > AiK.PingEnemyRange * AiK.PingEnemyRange ||
                !AiSight.Look(this, eye, player.Rotation, player.FovAngle, AiSight.ModeOf(player), enemy, PersonsEye).Visible) continue;
            Teams[team].Call(enemy, at, Now, player);
            any = true;
        }

        return any;
    }

    private static readonly AiDifficulty PersonsEye = AiDifficulty.For(AiSkill.Expert);

    private void WatchPeople()
    {
        float now = Now;
        if (now - _peopleAt < HumanLookSeconds && now >= _peopleAt) return;
        _peopleAt = now;
        for (int i = _people.Count - 1; i >= 0; i--)
            if (_people[i].Controller.bDeleteMe) _people.RemoveAt(i);
        if (FreeForAll)
        {
            _people.Clear();
        }
        else
        {
            foreach (SPlayerController pc in Level.DynamicActors<SPlayerController>())
            {
                if (pc.bDeleteMe || pc.Player is AiViewport || BotOf(pc) is not null) continue;
                Person? person = null;
                foreach (Person p in _people)
                    if (ReferenceEquals(p.Controller, pc)) person = p;
                if (person is null) _people.Add(person = new Person(pc) { SeenAt = now });
                Follow(person, now);
            }
        }

        foreach (AiTeamBoard board in Teams)
        {
            board.PeopleSeeTo.Clear();
            foreach (Person p in _people)
                if (p.Team == board.Team && p.Objective is { } objective) board.PeopleSeeTo.Add(objective);
        }
    }

    private void Follow(Person person, float now)
    {
        SPlayerController pc = person.Controller;
        var pawn = pc.Pawn as SBasePawn;
        person.Listens = pc.PlayerReplicationInfo is { bOnlySpectator: false, Team: not null };
        person.Team = pawn is SPAWNDEFENSE ? 1 : pawn is SPawnAttaque ? 0 :
            pc.PlayerReplicationInfo?.Team is TeamInfo side ? side.TeamIndex : -1;
        float dt = Math.Clamp(now - person.SeenAt, 0f, 1f);
        person.SeenAt = now;
        if (!ReferenceEquals(pawn, person.Pawn))
        {
            person.Pawn = pawn;
            person.Signs.Clear();
            person.Objective = null;
        }

        if (pawn is not { bDeleteMe: false, Health: > 0, bSleeping: false, bLyingOnGround: false })
        {
            person.Signs.Clear();
            person.Objective = null;
            return;
        }

        if (now > person.Until || person.Objective is { } old && !WorthDoing(old, pawn)) person.Objective = null;
        SObjectiveTrigger? best = null;
        float bestSigns = HumanSureSeconds, bestDistance = float.MaxValue;
        foreach (SObjectiveTrigger t in _triggers)
        {
            float d = WorthDoing(t, pawn) ? (t.Location - pawn.Location).Size() : float.MaxValue;
            // A hacker stands at the terminal. Farther away the person is only near a teammate's hack.
            if (person.Team == 0 && t.bTriggering && d > HumanAtIt) d = float.MaxValue;
            if (d > HumanHeadsFor)
            {
                person.Signs.Remove(t);
                continue;
            }

            (float before, float signs) = person.Signs.TryGetValue(t, out var known) ? known : (d, 0f);
            bool heads = dt > 0f && (before - d) / dt > HumanApproachSpeed;
            // A person standing near a live alarm or charge may not have noticed it.
            bool alarm = person.Team == 1 && Alarming(t);
            if (d < HumanAtIt || alarm && heads && d < HumanAnswersAlarm) signs = HumanSureSeconds;
            else if (heads || d < HumanNear && !alarm) signs = MathF.Min(HumanSureSeconds, signs + dt);
            else signs = MathF.Max(0f, signs - dt);
            person.Signs[t] = (d, signs);
            if (signs < bestSigns || signs == bestSigns && d >= bestDistance) continue;
            best = t;
            bestSigns = signs;
            bestDistance = d;
        }

        if (best is null) return;
        person.Objective = best;
        person.Until = now + HumanIntentSeconds;
    }

    private static bool Alarming(SObjectiveTrigger t) => t is SComputerObjectiveTrigger or SBombTargetObjectiveTrigger && t.bTriggering;

    /// <summary>True for an objective that can still be acted on: one not taken, or a live charge for a merc.</summary>
    private bool WorthDoing(SObjectiveTrigger t, SBasePawn pawn) =>
        MercDefence.Defensible(this, t) && (pawn is SPAWNDEFENSE || t is not SBombTargetObjectiveTrigger { bTriggering: true });

    /// <summary>True while a hack or a charge that everybody was told of is in progress.</summary>
    internal bool ObjectiveUnderAttack()
    {
        foreach (SObjectiveTrigger t in _triggers)
            if (!t.bDeleteMe && t.bTriggering && Alarming(t) && MercDefence.Defensible(this, t)) return true;
        return false;
    }

    private void GatherTriggers()
    {
        // Objectives are placed in the map, so find them once. Check once a second on a map without any.
        if (_triggers.Count > 0 || Now - _triggersAt < 1f && Now >= _triggersAt) return;
        _triggersAt = Now;
        foreach (SObjectiveTrigger t in Level.AllActors<SObjectiveTrigger>())
            if (!t.bDeleteMe) _triggers.Add(t);
    }
}
