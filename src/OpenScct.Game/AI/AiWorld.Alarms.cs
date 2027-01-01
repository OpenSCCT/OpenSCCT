using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>How merc bots answer the map's alarms. These are bot choices, not game values.</summary>
[Provenance(ProvenanceKind.Estimated, "Bot play choice: OpenSCCT's own numbers for answering an alarm")]
public static class AlarmK
{
    /// <summary>How often the map's alarms are looked up again (s).</summary>
    public const float GatherSeconds = 2f;

    /// <summary>An answer ends this long after the last call, and this long after the first in any case (s).</summary>
    public const float LastsSeconds = 45f, LongestSeconds = 75f;

    /// <summary>How long calls from a place are ignored after an empty search, at first and at most (s).</summary>
    public const float QuietSeconds = 20f, QuietMost = 80f;

    /// <summary>A call this far from the last empty search counts as new (uu).</summary>
    public const float NewPlace = 700f;

    /// <summary>Empty answers are forgotten after this long without a call (s).</summary>
    public const float ForgetSeconds = 120f;

    /// <summary>Farthest a second merc comes along from (uu). Only with another merc staying behind.</summary>
    public const float SecondRange = 4000f;

    /// <summary>A person of the team this close to the place handles it (uu).</summary>
    public const float PersonNear = 900f;

    /// <summary>Time to react and set off on top of the reaction time, at the middle of the trait (s).</summary>
    public const float SetOffSeconds = 0.8f;

    /// <summary>How long a merc with no interest in objectives lets a hack alarm ring (s).</summary>
    public const float SlowHackSeconds = 4f;

    /// <summary>Score of the answer, and the score that interrupts mine laying or an errand.</summary>
    public const float Score = 1.5f, Interrupts = 1.95f;

    /// <summary>How recent a tracker's catch must be to act on, and the pause after an empty search (s).</summary>
    public const float TrackerFresh = 6f, TrackerQuiet = 25f;

    /// <summary>Locked terminals checked after the search, their distance (uu) and the time at each (s).</summary>
    public const int LocksLookedAt = 2;

    public const float LockReach = 3500f, LockSeconds = 2.5f;
}

// The map's alarms (beams, cameras, sensors) as every merc's HUD shows them: a message and a mark on the device
// (docs/AI.md, "Alarms"). The team settles who goes, as for a hack.
public sealed partial class AiWorld
{
    /// <summary>One source of alarms and the team's answer to it.</summary>
    internal sealed class AlarmCall(Actor source)
    {
        public Actor Source { get; } = source;

        /// <summary>The marked place.</summary>
        public FVector Place;

        /// <summary>True while somebody should handle it. A new answer has a new <see cref="Round"/>.</summary>
        public bool Open;

        public int Round;
        public float RaisedAt = -100f, ToldAt = -100f;
        public AiController? First, Second;

        /// <summary>The second merc has checked the terminals, so nobody else comes along.</summary>
        public bool PairDone;

        /// <summary>Answers in a row that found nobody.</summary>
        public int Vain;

        /// <summary>Disks carried by the spy this is about (Disk Hunt).</summary>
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

    /// <summary>Reads the alarms from the state the HUD uses. A decoy that fools the alarm fools the bots.</summary>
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

    /// <summary>Reports something at <paramref name="place"/> to the mercs, as the HUD does.</summary>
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
            // The same beam again soon after an empty search is ignored.
            if (now < call.QuietUntil && (place - call.QuietAt).Size() < AlarmK.NewPlace) return;
            call.Open = true;
            call.Round++;
            call.RaisedAt = now;
            call.First = call.Second = null;
            call.PairDone = false;
        }

        call.Place = place;
    }

    /// <summary>Ends the answer: the place was searched, or a spy turned up there.</summary>
    internal void CloseAlarm(AlarmCall call, bool found)
    {
        if (!call.Open) return;
        call.Open = false;
        call.First = call.Second = null;
        call.Vain = found ? 0 : call.Vain + 1;
        call.QuietAt = call.Place;
        call.QuietUntil = found ? Now : Now + MathF.Min(AlarmK.QuietMost, AlarmK.QuietSeconds * call.Vain);
    }

    /// <summary>The alarm this merc should answer, or null. Nearest first, and one merc stays behind.</summary>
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
            // A merc focused on objectives comes from farther away. One who is not leaves it to the others.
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
