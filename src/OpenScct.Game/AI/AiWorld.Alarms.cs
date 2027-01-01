using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>How the merc bots answer the map's alarms (play choices).</summary>
[Provenance(ProvenanceKind.Estimated, "Bot play choice: OpenSCCT's own numbers for answering an alarm")]
public static class AlarmK
{
    /// <summary>The alarms of the map are looked up again this often (s): they are placed with it.</summary>
    public const float GatherSeconds = 2f;

    /// <summary>An answer ends this long after the last call, and this long after the first whatever is still called (s).</summary>
    public const float LastsSeconds = 45f, LongestSeconds = 75f;

    /// <summary>Nothing found: further calls from the same place are left alone this long a time, and at most this long (s).</summary>
    public const float QuietSeconds = 20f, QuietMost = 80f;

    /// <summary>A call this far from the place that was searched for nothing is news (uu).</summary>
    public const float NewPlace = 700f;

    /// <summary>With no call this long the empty answers are forgotten (s).</summary>
    public const float ForgetSeconds = 120f;

    /// <summary>A second merc goes along from no farther off than this (uu), and only where one more stays behind.</summary>
    public const float SecondRange = 4000f;

    /// <summary>A person of the team this near the place sees to it (uu).</summary>
    public const float PersonNear = 900f;

    /// <summary>The time to take the call in and set off beside the reaction time, at the middle of the trait (s).</summary>
    public const float SetOffSeconds = 0.8f;

    /// <summary>How long a merc with no mind for the objectives lets a hack ring before he goes (s).</summary>
    public const float SlowHackSeconds = 4f;

    /// <summary>The answer's score, and the score that takes a guard off his mines and anybody off an errand.</summary>
    public const float Score = 1.5f, Interrupts = 1.95f;

    /// <summary>A tracker that has caught a spy, within this many seconds, and the pause after a search there for nothing (s).</summary>
    public const float TrackerFresh = 6f, TrackerQuiet = 25f;

    /// <summary>Locked terminals looked at after the search, no farther from the place than this (uu), and for how long each (s).</summary>
    public const int LocksLookedAt = 2;

    public const float LockReach = 3500f, LockSeconds = 2.5f;
}

// The map's alarms (laser beams, cameras, sensors) as every merc's HUD shows them: a line when one goes off, and a mark
// on the device that set it off (docs/AI.md, "Alarms"). Who goes is settled for the team, as for a hack.
public sealed partial class AiWorld
{
    /// <summary>One source of calls and what the team makes of it.</summary>
    internal sealed class AlarmCall(Actor source)
    {
        public Actor Source { get; } = source;

        /// <summary>The marked place.</summary>
        public FVector Place;

        /// <summary>Somebody should see to it. A new answer has another <see cref="Round"/>.</summary>
        public bool Open;

        public int Round;
        public float RaisedAt = -100f, ToldAt = -100f;
        public AiController? First, Second;

        /// <summary>The second one has looked at the terminals: nobody else goes along.</summary>
        public bool PairDone;

        /// <summary>Answers in a row that found nobody.</summary>
        public int Vain;

        /// <summary>The disks the spy it is about carries (Disk Hunt).</summary>
        public int Weight;

        public float QuietUntil = -100f;
        internal FVector QuietAt;
        internal bool WasOn;
        internal float WasStarted;
    }

    private readonly List<SAlarm> _alarms = new();
    private readonly List<AlarmCall> _calls = new();
    private float _alarmsAt = -100f;

    internal IReadOnlyList<AlarmCall> AlarmCalls => _calls;

    /// <summary>
    /// Reads the alarms once a tick. An alarm tells the mercs when it goes off and starts its countdown again each time it
    /// tells them once more, so both show in the replicated state the HUD reads. Its mark is the device that set it off;
    /// without one the terminals it locks say where to look. A decoy that fools the alarm fools the bots too.
    /// </summary>
    private void HearAlarms()
    {
        if (FreeForAll) return;
        float now = Now;
        if (now - _alarmsAt >= AlarmK.GatherSeconds || now < _alarmsAt)
        {
            _alarmsAt = now;
            _alarms.Clear();
            foreach (SAlarm alarm in Level.AllActors<SAlarm>())
                if (!alarm.bDeleteMe) _alarms.Add(alarm);
        }

        foreach (SAlarm alarm in _alarms)
        {
            AlarmCall? call = CallOf(alarm);
            if (!alarm.bAlarmOn || alarm.bDeleteMe)
            {
                if (call is not null) call.WasOn = false;
                continue;
            }

            if (call is { WasOn: true } && call.WasStarted == alarm.StartTime) continue;
            if (call is null) _calls.Add(call = new AlarmCall(alarm));
            call.WasOn = true;
            call.WasStarted = alarm.StartTime;
            if (alarm.TriggerActor is { iPriority: >= OpenScct.Game.Devices.DeviceK.HudPriority } marked) Raise(call, marked.Location, now);
            else if (LockedBy(alarm) is { } locked) Raise(call, locked.Location, now);
        }

        foreach (AlarmCall call in _calls)
        {
            if (!call.Open) continue;
            if (call.Source.bDeleteMe || now - call.ToldAt > AlarmK.LastsSeconds || now - call.RaisedAt > AlarmK.LongestSeconds)
                CloseAlarm(call, found: false);
        }
    }

    private AlarmCall? CallOf(Actor source)
    {
        foreach (AlarmCall call in _calls)
            if (ReferenceEquals(call.Source, source)) return call;
        return null;
    }

    private SObjectiveTrigger? LockedBy(SAlarm alarm)
    {
        foreach (SObjectiveTrigger? t in alarm.ObjectiveTriggersToLock)
            if (t is not null && MercDefence.Defensible(this, t)) return t;
        return null;
    }

    /// <summary>The HUD tells the mercs that something is going on at <paramref name="place"/>.</summary>
    internal void RaiseAlarm(Actor source, FVector place)
    {
        if (FreeForAll) return;
        AlarmCall? call = CallOf(source);
        if (call is null) _calls.Add(call = new AlarmCall(source));
        Raise(call, place, Now);
    }

    private static void Raise(AlarmCall call, FVector place, float now)
    {
        if (now - call.ToldAt > AlarmK.ForgetSeconds) call.Vain = 0;
        call.ToldAt = now;
        if (!call.Open)
        {
            // The same beam again right after a search that found nobody: not the whole way back at every call.
            if (now < call.QuietUntil && (place - call.QuietAt).Size() < AlarmK.NewPlace) return;
            call.Open = true;
            call.Round++;
            call.RaisedAt = now;
            call.First = call.Second = null;
            call.PairDone = false;
        }

        call.Place = place;
    }

    /// <summary>The place has been looked at, or a spy turned up there.</summary>
    internal void CloseAlarm(AlarmCall call, bool found)
    {
        if (!call.Open) return;
        call.Open = false;
        call.First = call.Second = null;
        call.Vain = found ? 0 : call.Vain + 1;
        call.QuietAt = call.Place;
        call.QuietUntil = found ? Now : Now + MathF.Min(AlarmK.QuietMost, AlarmK.QuietSeconds * call.Vain);
    }

    /// <summary>
    /// The alarm <paramref name="bot"/> sees to, or null. The nearest free merc goes; a second one goes along where a
    /// third stays behind. One merc of two holds what is left, however many alarms ring. A bot that plays for itself goes
    /// whoever else does, until a search has found nobody.
    /// </summary>
    internal AlarmCall? AlarmFor(AiController bot, float now, out bool second)
    {
        second = false;
        AlarmCall? alone = null;
        foreach (AlarmCall call in _calls)
        {
            if (!call.Open || PersonSeesTo(call.Place)) continue;
            if (!FreeForMapAlarm(call.First)) call.First = null;
            if (!FreeForMapAlarm(call.Second)) call.Second = null;
            if (ReferenceEquals(call.First, bot)) return call;
            if (ReferenceEquals(call.Second, bot))
            {
                second = true;
                return call;
            }

            if (call.Vain == 0 && bot.PlaysAlone(now)) alone ??= call;
        }

        if (alone is not null) return alone;
        int mercs = 0, away = 0;
        foreach (SPAWNDEFENSE merc in Level.DynamicActors<SPAWNDEFENSE>())
            if (merc is { bDeleteMe: false, Health: > 0, bSleeping: false, bLyingOnGround: false }) mercs++;
        foreach (AlarmCall call in _calls)
        {
            if (!call.Open) continue;
            if (call.First is not null) away++;
            if (call.Second is not null) away++;
        }

        int most = Math.Max(1, mercs - 1);
        foreach (AlarmCall call in ByWeight())
        {
            if (!call.Open || away >= most || PersonSeesTo(call.Place)) continue;
            if (call.First is null && Nearest(call, now) is { } first)
            {
                call.First = first;
                away++;
                if (ReferenceEquals(first, bot)) return call;
            }

            if (call.First is null || call.Second is not null || call.PairDone || call.Vain > 0 || away >= most || Nearest(call, now) is not { } other ||
                (other.Pawn!.Location - call.Place).Size() > AlarmK.SecondRange) continue;
            call.Second = other;
            away++;
            if (!ReferenceEquals(other, bot)) continue;
            second = true;
            return call;
        }

        return null;
    }

    private AiController? Nearest(AlarmCall call, float now)
    {
        AiController? best = null;
        float bestScore = float.MaxValue;
        foreach (AiController mate in _bots)
        {
            if (!FreeForMapAlarm(mate) || mate.PlaysAlone(now) || Answers(mate)) continue;
            FVector way = mate.Pawn!.Location - call.Place;
            // One whose mind is on the objectives goes from farther off, one with none leaves it to the others.
            float score = (NavFollower.Horizontal(way) + (2f * MathF.Abs(way.Z))) /
                (mate.Personality.Aggression * (1f + (.5f * mate.Traits.Lean(AiTrait.Objective))));
            if (score >= bestScore) continue;
            best = mate;
            bestScore = score;
        }

        return best;
    }

    private bool Answers(AiController bot)
    {
        foreach (AlarmCall call in _calls)
            if (call.Open && (ReferenceEquals(call.First, bot) || ReferenceEquals(call.Second, bot))) return true;
        return false;
    }

    private static bool FreeForMapAlarm(AiController? bot) => bot is not null && AvailableForAlarm(bot) &&
        bot.Brain is not MercAi { Goal: MercAi.GEngage or MercAi.GFinish or MercAi.GDefuse or MercAi.GBombWatch } &&
        bot.Brain is not MercAi { Goal: MercAi.GRespond, FollowsLeftHack: false };

    private bool PersonSeesTo(FVector place)
    {
        foreach (Person p in _people)
            if (p is { Team: 1, Pawn: { bDeleteMe: false, Health: > 0, bSleeping: false, bLyingOnGround: false } pawn } &&
                (pawn.Location - place).SizeSquared() < AlarmK.PersonNear * AlarmK.PersonNear) return true;
        return false;
    }
}
