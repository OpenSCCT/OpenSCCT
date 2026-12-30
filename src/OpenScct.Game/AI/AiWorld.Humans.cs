using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

// The people on the bots' own side (docs/AI.md, "Playing with people"): what each is about to do, read from what the
// radar and the screen show his team mates: where he is, where he goes and what he uses. The bots share the objectives
// out with him as they do among themselves.
public sealed partial class AiWorld
{
    private const float HumanLookSeconds = 0.25f;

    /// <summary>An objective this far off can be what he heads for; this near he is at it; this near he uses it (uu).</summary>
    private const float HumanHeadsFor = 2500f, HumanNear = 500f, HumanAtIt = 250f;

    /// <summary>Closing in this fast counts as heading for it (uu/s).</summary>
    private const float HumanApproachSpeed = 100f;

    /// <summary>So long he must head for it or stay by it, and so long the belief outlasts the last sign of it (s).</summary>
    private const float HumanSureSeconds = 1.5f, HumanIntentSeconds = 4f;

    /// <summary>A merc person this near a hacked terminal is taken to answer the alarm (uu).</summary>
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

    /// <summary>What a person on <paramref name="team"/> is going for or doing, or null when nobody shows it.</summary>
    public SObjectiveTrigger? HumanIntent(int team)
    {
        foreach (Person p in _people)
            if (p.Team == team && p.Objective is { } objective) return objective;
        return null;
    }

    /// <summary>True while a person on <paramref name="team"/> sees to <paramref name="actor"/>: the bots of his side leave it to him.</summary>
    public bool IsHumanTarget(Actor actor, int team)
    {
        foreach (Person p in _people)
            if (p.Team == team && ReferenceEquals(p.Objective, actor)) return true;
        return false;
    }

    /// <summary>A person who plays (dead or alive) is on <paramref name="team"/>, so a bot's words have a reader.</summary>
    public bool HumanListens(int team)
    {
        foreach (Person p in _people)
            if (p.Team == team && p.Listens) return true;
        return false;
    }

    /// <summary>
    /// A person of the other side has tapped <paramref name="bot"/> and reads its words. A bot learns nothing from it: it
    /// only writes down what it would tell a team mate.
    /// </summary>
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

    /// <summary>
    /// A person marks a spot for his team. An enemy he can see there is reported as a team mate's call would be; a mark
    /// with nobody in his view tells nothing about where enemies are.
    /// </summary>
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
            // Whoever hacks it stands at it: from farther off he only stands by a mate's hack.
            if (person.Team == 0 && t.bTriggering && d > HumanAtIt) d = float.MaxValue;
            if (d > HumanHeadsFor)
            {
                person.Signs.Remove(t);
                continue;
            }

            (float before, float signs) = person.Signs.TryGetValue(t, out var known) ? known : (d, 0f);
            bool heads = dt > 0f && (before - d) / dt > HumanApproachSpeed;
            // Someone who only stands about near a live alarm or a charge may not have noticed it.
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

    /// <summary>What a person of the side can still do something about: the objectives left, and for a merc a charge that burns.</summary>
    private bool WorthDoing(SObjectiveTrigger t, SBasePawn pawn) =>
        MercDefence.Defensible(this, t) && (pawn is SPAWNDEFENSE || t is not SBombTargetObjectiveTrigger { bTriggering: true });

    /// <summary>A hack or a charge the alarm tells everybody of is under way.</summary>
    internal bool ObjectiveUnderAttack()
    {
        foreach (SObjectiveTrigger t in _triggers)
            if (!t.bDeleteMe && t.bTriggering && Alarming(t) && MercDefence.Defensible(this, t)) return true;
        return false;
    }

    private void GatherTriggers()
    {
        // A map's objectives are placed ones: found once, looked for once a second on a map without any.
        if (_triggers.Count > 0 || Now - _triggersAt < 1f && Now >= _triggersAt) return;
        _triggersAt = Now;
        foreach (SObjectiveTrigger t in Level.AllActors<SObjectiveTrigger>())
            if (!t.bDeleteMe) _triggers.Add(t);
    }
}
