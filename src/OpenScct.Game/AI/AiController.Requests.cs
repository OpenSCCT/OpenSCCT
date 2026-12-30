using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

// What a bot asks of its side, and the little it says about itself: help, healing, a refill, a boost, what it goes for,
// that it comes, thanks (docs/AI.md, "What they ask for"). It asks only for what it knows itself. The words go to the
// people of its side, and to an enemy person who has tapped the bot. The other bots answer without them.
public sealed partial class AiController
{
    /// <summary>The words' own random numbers: the other choices of a seeded match keep theirs.</summary>
    private SimRandom Words => _words ??= World.Level.World.CreateRandom(1000 + Index, 82);

    private SimRandom? _words;
    private readonly float[] _needSince = new float[AiRequestK.Kinds];
    private readonly object?[] _needAbout = new object?[AiRequestK.Kinds];
    private string? _lastLine;
    private SBasePawn? _requestLife;
    private SBasePawn? _reviver;
    private bool _wasDown;
    private int _healthThen;

    /// <summary>Requests made in the match, by <see cref="AiRequest"/>, whether anybody was there to read them or not (diagnostics).</summary>
    internal int[] Requested { get; } = new int[AiRequestK.Kinds];

    /// <summary>Twice a second: what the bot needs now, and what others asked of it.</summary>
    private void SeeToRequests(SBasePawn pawn, float now)
    {
        if (World.FreeForAll || Route is not null || Held || Stopped || Difficulty.Teamwork <= 0f) return;
        if (!ReferenceEquals(pawn, _requestLife))
        {
            _requestLife = pawn;
            Array.Clear(_needAbout);
            _reviver = null;
            _wasDown = false;
            _healthThen = pawn.Health;
        }

        bool down = pawn.bSleeping && pawn.bLyingOnGround;
        NoteHelp(pawn, down, now);
        SayComing(now);
        if (!MateLives(pawn)) return;

        int team = Team & 1;
        float health = pawn.Health / (float)Math.Max(1, SHealMateInteraction.DefaultHealth(pawn));
        // In the classic voice mode nobody hears the ones who are down.
        bool mute = Controller.GameReplicationInfo is { VoiceChatMode: EVoiceChatMode.VCM_Classic };
        bool grabbed = InGrab();
        if (Needs(AiRequest.Down, down && !mute ? pawn : null, now)) Ask(AiRequest.Down, pawn, pawn.Location, null, AiMark.Place);
        if (Needs(AiRequest.Grabbed, grabbed && !down ? pawn : null, now)) Ask(AiRequest.Grabbed, pawn, pawn.Location, null, AiMark.Place);
        if (down || grabbed) return;

        bool fire = now - HurtAt < AiRequestK.FireSeconds && health <= AiRequestK.LosingHealth;
        if (Needs(AiRequest.Fire, fire ? (object?)Attacker() ?? pawn : null, now)) Ask(AiRequest.Fire, _needAbout[(int)AiRequest.Fire]!, pawn.Location, null, AiMark.Place);

        SObjectiveTrigger? attacked = pawn is SPAWNDEFENSE ? OutOfReach(pawn) : null;
        if (Needs(AiRequest.Objective, attacked, now)) Ask(AiRequest.Objective, attacked!, attacked!.Location, attacked, AiMark.Place);

        SObjectiveTrigger? guarded = Brain is SpyAi spy ? spy.GuardedObjective(now) : null;
        if (Needs(AiRequest.Guarded, guarded, now)) Ask(AiRequest.Guarded, guarded!, guarded!.Location, guarded, AiMark.Place);

        bool quiet = now - HurtAt >= AiRequestK.QuietSeconds && pawn.Physics == EPhysics.PHYS_Walking && !EnemyInSight() && Brain is not SpyAi { AtTerminal: true };
        bool heal = quiet && health < AiRequestK.HurtHealth && Brain?.Errand != AiErrand.Health && !StationNear(pawn, now) && HealerLives(pawn) && !TeamPlay.HealerComes(pawn);
        if (Needs(AiRequest.Heal, heal ? pawn : null, now)) Ask(AiRequest.Heal, pawn, pawn.Location, null, MarkForPerson(pawn));

        // Only a person has to be asked: a bot is walked up to.
        SBasePawn? pack = quiet ? TeamPlay.PersonWithRefill(pawn) : null;
        if (Needs(AiRequest.Refill, pack, now)) Ask(AiRequest.Refill, pack!, pawn.Location, null, MarkForPerson(pawn));

        SObjectiveTrigger? going = World.HumanListens(team) && TeamPlay.Goal == TeamGoal.None ? GoesFor(pawn) : null;
        if (Needs(AiRequest.Going, going, now) && World.Teams[team].Requests.MayAsk(this, AiRequest.Going, going!, now) &&
            World.Teams[team].Requests.Quiet(now, AiK.TalkTeamSeconds))
        {
            // Not every time: a player does not call out every step either.
            if (Words.FRand() < 0.35f + (0.5f * MathF.Min(1f, Teamwork))) Ask(AiRequest.Going, going!, going!.Location, going, null);
            else World.Teams[team].Requests.Add(this, AiRequest.Going, going!, now, said: false);
        }

        if (!World.HumanListens(team)) SayGoingToTap(pawn, now);
    }

    private SObjectiveTrigger? _tapGoing;
    private float _tapGoingNext = -100f;

    /// <summary>
    /// "Going for it" with only an enemy to read it. The side's list of requests does not hear of it: an entry there would
    /// hold back what the bots ask of each other.
    /// </summary>
    private void SayGoingToTap(SBasePawn pawn, float now)
    {
        if (now < _tapGoingNext || TeamPlay.Goal != TeamGoal.None || !World.Teams[Team & 1].Requests.Quiet(now, AiK.TalkTeamSeconds) ||
            !World.IsTapped(this) || GoesFor(pawn) is not { } going || ReferenceEquals(going, _tapGoing)) return;
        _tapGoing = going;
        _tapGoingNext = now + AiRequestK.Rest(AiRequest.Going);
        if (Words.FRand() < 0.35f + (0.5f * MathF.Min(1f, Teamwork))) Write(Wording(AiRequest.Going, pawn, going.Location, going));
    }

    // ---- needs --------------------------------------------------------------------------------------------------------

    /// <summary>True once the need <paramref name="about"/> (null for none) has stood long enough to be brought up.</summary>
    private bool Needs(AiRequest kind, object? about, float now)
    {
        int k = (int)kind;
        if (!ReferenceEquals(about, _needAbout[k]))
        {
            _needAbout[k] = about;
            _needSince[k] = now;
        }

        if (about is null) return false;
        float delay = AiRequestK.Delay(kind);
        if (!AiRequestK.Urgent(kind)) delay += AiRequestK.ShyDelaySeconds * MathF.Max(0f, 1f - Teamwork);
        return now - _needSince[k] >= delay;
    }

    private bool InGrab()
    {
        string state = Controller.GetStateName().ToString();
        return (state.StartsWith("s_GrabbedByPlayer", StringComparison.Ordinal) || state.StartsWith("s_GrabbedFromLedge", StringComparison.Ordinal)) &&
            !state.Contains("Released", StringComparison.Ordinal);
    }

    /// <summary>The enemy he sees near him, who is the one hurting him.</summary>
    private Pawn? Attacker()
    {
        foreach (AiContact c in Memory.Contacts)
            if (c.Visible && c.Confirmed) return c.Pawn;
        return null;
    }

    private bool EnemyInSight() => Attacker() is not null;

    /// <summary>Anybody of his side alive to hear him.</summary>
    private bool MateLives(SBasePawn pawn)
    {
        foreach (SBasePawn mate in World.Level.DynamicActors<SBasePawn>())
            if (!mate.bDeleteMe && mate.Health > 0 && !ReferenceEquals(mate, pawn) && mate is not Svm.SpyClone && mate.SPawnType == pawn.SPawnType) return true;
        return false;
    }

    private static bool HealerLives(SBasePawn pawn)
    {
        foreach (SBasePawn mate in pawn.XLevel!.DynamicActors<SBasePawn>())
        {
            if (!mate.bDeleteMe && mate.Health > 0 && !mate.bLyingOnGround && !ReferenceEquals(mate, pawn) && mate.SPawnType == pawn.SPawnType &&
                mate.Controller is SPlayerController { iHealShot: > 0 } && (mate.Location - pawn.Location).SizeSquared() < AiRequestK.MateRange * AiRequestK.MateRange) return true;
        }

        return false;
    }

    private bool StationNear(SBasePawn pawn, float now)
    {
        foreach (SInfirmary station in World.Devices.HealthStations)
        {
            if (!station.bDeleteMe && !station.bHidden && station.InteractionObj is { bUsable: true } entry &&
                !(station.LastUseTime > 0f && now < station.LastUseTime + station.ReUseTime) &&
                ObjectiveNatives.UsableByAllows(entry.UsableBy, ObjectiveNatives.PawnTypeOf(Controller)) &&
                (station.Location - pawn.Location).SizeSquared() < AiRequestK.StationRange * AiRequestK.StationRange) return true;
        }

        return false;
    }

    /// <summary>
    /// An alarm or an armed bomb, as his HUD shows it, that this merc cannot see to: far off, in a fight, or on his way to
    /// another one. Nobody else of the side is near it, as his radar shows.
    /// </summary>
    private SObjectiveTrigger? OutOfReach(SBasePawn pawn)
    {
        if (Brain is not MercAi merc) return null;
        foreach (SObjectiveTrigger t in World.Objectives)
        {
            if (t.bDeleteMe || !t.bTriggering || t is not (SComputerObjectiveTrigger or SBombTargetObjectiveTrigger) || World.IsHumanTarget(t, 1) ||
                t is SComputerObjectiveTrigger terminal && World.IsTaken(terminal)) continue;
            float d = (t.Location - pawn.Location).Size();
            bool elsewhere = merc.AnswersTo is { } other && !ReferenceEquals(other, t);
            if (!(d > AiRequestK.TooFar || elsewhere || merc.Goal == MercAi.GEngage && d > 1200f)) continue;
            bool covered = false;
            foreach (AiController mate in World.Bots)
                covered |= !ReferenceEquals(mate, this) && mate.Pawn is { Health: > 0, bLyingOnGround: false } && mate.Brain is MercAi { AnswersTo: { } his } && ReferenceEquals(his, t);
            if (!covered) return t;
        }

        return null;
    }

    /// <summary>The objective he has set out for, while he is still some way off. A person who goes there himself knows.</summary>
    private SObjectiveTrigger? GoesFor(SBasePawn pawn)
    {
        SObjectiveTrigger? to = Brain switch
        {
            SpyAi { AtTerminal: false } spy => spy.Wanted as SObjectiveTrigger,
            MercAi { AnswersTo: { } alarm } when (alarm.Location - pawn.Location).SizeSquared() < AiRequestK.TooFar * AiRequestK.TooFar => alarm,
            _ => null,
        };
        return to is not null && !World.IsHumanTarget(to, Team & 1) &&
            (to.Location - pawn.Location).SizeSquared() > AiRequestK.GoingRange * AiRequestK.GoingRange ? to : null;
    }

    /// <summary>A mark helps when no person is near enough to see him.</summary>
    private AiMark? MarkForPerson(SBasePawn pawn) =>
        World.PersonNear(Team, pawn.Location, AiRequestK.MarkRange) is { } near && World.LineOpen(near.Location, pawn.Location) ? null : AiMark.Place;

    // ---- saying it ------------------------------------------------------------------------------------------------------

    /// <summary>A request a team move makes for itself (a boost, a hoist).</summary>
    internal bool Request(AiRequest kind, object about, FVector? at, SObjectiveTrigger? objective, AiMark? mark = null) =>
        Pawn is { } pawn && Ask(kind, about, at ?? pawn.Location, objective, mark);

    /// <summary>
    /// Brings it up with the side: a bot may take it on, and the people read it. False when it was brought up lately, or the
    /// side has just read something else.
    /// </summary>
    private bool Ask(AiRequest kind, object about, FVector at, SObjectiveTrigger? objective, AiMark? mark)
    {
        float now = World.Now;
        int team = Team & 1;
        AiRequestBoard board = World.Teams[team].Requests;
        if (Pawn is not { } pawn || World.FreeForAll || Difficulty.Teamwork <= 0f || !board.MayAsk(this, kind, about, now)) return false;
        bool heard = World.HumanListens(team);
        // The words of a climb that is under way come at once or never.
        bool move = kind is AiRequest.Boost or AiRequest.Hoist or AiRequest.Lift;
        bool quiet = move || board.Quiet(now, kind is AiRequest.Thanks ? AiRequestK.AnswerLineSeconds : AiRequestK.Urgent(kind) ? AiRequestK.UrgentLineSeconds : AiK.TalkTeamSeconds);
        if (heard && !quiet) return false;
        AiRequestBoard.Entry entry = board.Add(this, kind, about, now, heard);
        Requested[(int)kind]++;
        if (World.HelperFor(this, pawn, kind, about, now) is { } helper) entry.TakeBy(helper, now);
        if (!heard)
        {
            // Only words for the enemy who tapped him, and no mark. A line that has to wait is dropped, so the bots ask each
            // other at the same moments with him and without him.
            if (!quiet || !World.IsTapped(this)) return true;
            entry.Overheard = true;
            Write(Wording(kind, pawn, at, objective));
            return true;
        }

        Write(Wording(kind, pawn, at, objective));
        if (mark is { } sign) World.Mark(this, sign, at);
        return true;
    }

    private string Wording(AiRequest kind, SBasePawn pawn, FVector at, SObjectiveTrigger? objective)
    {
        // Where he is he names as he sees it on his own screen, by the zone he stands in.
        string? place = World.PlaceName(at, kind == AiRequest.Boost ? null : pawn);
        bool spy = pawn is SPawnAttaque;
        string[] lines = kind == AiRequest.Going && objective is not null
            ? AiLines.ForGoing(objective, spy, pawn.CarriedFlag is not null)
            : kind == AiRequest.Fire && EnemyInSight() ? AiLines.ForFight(spy) : AiLines.For(kind, spy, objective is not null);
        return AiLines.Fill(Pick(lines), place, objective is null ? null : World.ObjectiveName(objective));
    }

    private void Write(string line)
    {
        float now = World.Now;
        _talkNext = MathF.Max(_talkNext, now + (AiK.TalkGapSeconds * 0.5f));
        World.Teams[Team & 1].Requests.NoteLine(now);
        World.Say(this, line);
    }

    /// <summary>One of the lines, not the one he used last.</summary>
    private string Pick(string[] lines)
    {
        string line = lines[Words.Rand(lines.Length)];
        if (line == _lastLine) line = lines[(Array.IndexOf(lines, line) + 1) % lines.Length];
        return _lastLine = line;
    }

    // ---- answers and thanks -----------------------------------------------------------------------------------------------

    /// <summary><paramref name="helper"/> has taken on what this bot asked for last.</summary>
    internal void AnswerFor(AiRequest kind, AiController helper, float now)
    {
        var entries = World.Teams[Team & 1].Requests.Entries;
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            if (entries[i].Kind != kind || !ReferenceEquals(entries[i].From, this)) continue;
            entries[i].TakeBy(helper, now);
            return;
        }
    }

    /// <summary>He has taken something on: one short word to the people who read the question.</summary>
    private void SayComing(float now)
    {
        AiRequestBoard board = World.Teams[Team & 1].Requests;
        AiRequestBoard.Entry? open = null;
        AiSpyPlays plays = World.Teams[Team & 1].Plays;
        foreach (AiRequestBoard.Entry e in board.Entries)
        {
            // Who draws a guard off is settled a little after the question.
            if (e.Kind == AiRequest.Guarded && e.Helper is null && now - e.Time < AiRequestK.AnswerLateSeconds &&
                ReferenceEquals(plays.Helper, this) && ReferenceEquals(plays.Objective, e.About)) e.TakeBy(this, now);
        }

        foreach (AiRequestBoard.Entry e in board.Entries)
            if (ReferenceEquals(e.Helper, this) && (e.Said || e.Overheard) && !e.Answered && now - e.HelperSince >= AiRequestK.AnswerSeconds) open = e;
        if (open is null) return;
        open.Answered = true;
        if (now - open.HelperSince > AiRequestK.AnswerLateSeconds || !World.HumanListens(Team & 1) && !World.IsTapped(this) || !board.Quiet(now, AiRequestK.AnswerLineSeconds) ||
            !board.MayAsk(this, AiRequest.Answer, board, now)) return;
        board.Add(this, AiRequest.Answer, board, now, said: true);
        Requested[(int)AiRequest.Answer]++;
        Write(Pick(open.Kind == AiRequest.Guarded ? AiLines.ForDiversion : AiLines.For(AiRequest.Answer, spy: false, named: false)));
    }

    /// <summary>A person got him up or healed him.</summary>
    private void NoteHelp(SBasePawn pawn, bool down, float now)
    {
        if (down)
        {
            foreach (SBasePawn mate in World.Level.DynamicActors<SBasePawn>())
            {
                if (World.IsPerson(mate) && mate.SPawnType == pawn.SPawnType && (mate.Location - pawn.Location).SizeSquared() < 300f * 300f &&
                    mate.Controller is SPlayerController pc && pc.GetStateName().ToString().StartsWith("s_ReanimateFriend", StringComparison.Ordinal)) _reviver = mate;
            }
        }
        else if (_wasDown && _reviver is { } reviver)
        {
            Thank(reviver);
            _reviver = null;
        }
        else if (pawn.Health > _healthThen && pawn.Health >= SHealMateInteraction.DefaultHealth(pawn) && Brain?.Errand != AiErrand.Health &&
            World.PersonNear(Team, pawn.Location, SMateInteraction.MateRange + 60f) is { } healer && !ReferenceEquals(healer, pawn))
        {
            // He stands before him: whoever healed him had to.
            if (((pawn.Location - healer.Location).SafeNormal() | healer.Rotation.Vector()) > 0.6f) Thank(healer);
        }

        _wasDown = down;
        _healthThen = pawn.Health;
    }

    /// <summary>A short thanks now and then, to a person only.</summary>
    internal void Thank(SBasePawn mate)
    {
        if (!World.IsPerson(mate) || !World.HumanListens(Team & 1)) return;
        if (Words.FRand() < AiRequestK.ThanksChance) Ask(AiRequest.Thanks, mate, mate.Location, null, null);
    }
}
