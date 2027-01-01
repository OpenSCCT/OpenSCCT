using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>Answers a map alarm: the marked device first, then the terminals it locks (docs/AI.md, "Alarms").</summary>
public sealed partial class MercAi
{
    public const int GAlarm = 11;

    private enum AlarmStage : byte { Run, Search, Locks }

    private AiWorld.AlarmCall? _call;
    private int _callRound;
    private bool _callSecond;
    private AlarmStage _alarmStage;
    private AiSearch? _alarmSearch;
    private AiContact? _alarmTrail;
    private FVector _alarmPlace, _alarmFloor;
    private float _alarmLookFrom = -1f;
    private readonly List<FVector> _alarmLocks = new();
    private float _hackHeardAt = -100f;
    private SComputerObjectiveTrigger? _hackHeard;

    /// <summary>Alarms answered, and alarms searched to the end (diagnostics).</summary>

    public int AlarmsSearched { get; private set; }

    /// <summary>Delay before setting off for an alarm, from reaction time and interest in objectives.</summary>
    internal float AlarmDelay
    {
        get
        {
            float mind = Traits.Factor(AiTrait.Objective);
            return Bot.ReactionTime + (AlarmK.SetOffSeconds / (mind * mind));
        }
    }

    /// <summary>True when the merc answers a hack now. Only one with no interest in objectives waits.</summary>
    private bool HeedsHack(float now)
    {
        if (!ReferenceEquals(_hackHeard, _alert))
        {
            _hackHeard = _alert;
            _hackHeardAt = now;
        }

        return now - _hackHeardAt >= AlarmK.SlowHackSeconds * MathF.Max(0f, -Traits.Lean(AiTrait.Objective));
    }

    /// <summary>Score of answering an alarm, or 0. A visible spy, a bomb and a hack come first.</summary>
    private float AlarmOption(float now)
    {
        if (World.AlarmFor(Bot, now, out bool second) is not { } call)
        {
            _call = null;
            return 0f;
        }

        if (now - call.RaisedAt < AlarmDelay) return 0f;
        if (!ReferenceEquals(call, _call) || call.Round != _callRound || second != _callSecond ||
            (call.Place - _alarmPlace).Size() > AlarmK.NewPlace * 0.5f)
        {
            _call = call;
            _callRound = call.Round;
            _callSecond = second;
            BeginAlarm(call, second, now);
        }

        return (Goal is GGuard or GErrand ? AlarmK.Interrupts : AlarmK.Score) + (.25f * Traits.Lean(AiTrait.Objective));
    }

    private void BeginAlarm(AiWorld.AlarmCall call, bool second, float now)
    {
        _alarmPlace = call.Place;
        _alarmLookFrom = -1f;
        _alarmTrail = null;
        _investigateArrived = -1f;
        _alarmFloor = FloorBelow(call.Place);
        _alarmLocks.Clear();
        if (call.Source is SAlarm alarm)
        {
            foreach (SObjectiveTrigger? t in alarm.ObjectiveTriggersToLock)
            {
                if (t is not null && Defensible(t) && (t.Location - call.Place).Size() < AlarmK.LockReach && GuardSpot(t, out FVector spot))
                    _alarmLocks.Add(spot);
            }

            FVector from = call.Place;
            _alarmLocks.Sort((a, b) => (a - from).SizeSquared().CompareTo((b - from).SizeSquared()));
            if (_alarmLocks.Count > AlarmK.LocksLookedAt) _alarmLocks.RemoveRange(AlarmK.LocksLookedAt, _alarmLocks.Count - AlarmK.LocksLookedAt);
        }

        // The second merc goes to the terminals. The first goes to the device.
        _alarmStage = second && _alarmLocks.Count > 0 ? AlarmStage.Locks : AlarmStage.Run;
    }

    /// <summary>The floor to run to for a device on a wall or ceiling.</summary>
    private FVector FloorBelow(FVector place)
    {
        FVector at = World.Collision.LineCheck(out FCheckResult hit, null, place - new FVector(0f, 0f, 900f), place, default, AiWorld.SightFlags)
            ? hit.Location + new FVector(0f, 0f, 20f) : place;
        int node = Follower.Graph.NearestNode(at, 0f, 400f);
        if (node < 0) node = Follower.Graph.NearestNode(place, 0f, 900f);
        return node < 0 ? at : Follower.Graph.Node(node).Floor;
    }

    private void AnswerAlarm(float now, ref AiPlan plan)
    {
        if (_call is not { } call) return;
        switch (_alarmStage)
        {
            case AlarmStage.Run:
                bool going = MoveTo(_alarmFloor, now, ref plan, sneak: false);
                if (OpeningWay) return;
                float left = (Feet - _alarmFloor).Size();
                if (left < 900f && World.LineOpen(AiSight.Eye(Pawn), _alarmFloor + new FVector(0f, 0f, AiK.SpyCrouchHeight)))
                    LookAtPlace(_alarmFloor + new FVector(0f, 0f, AiK.SpyCrouchHeight), ref plan);
                if (left > 150f && !Follower.Arrived && (going || !Follower.Failed)) return;
                _alarmStage = AlarmStage.Search;
                _alarmTrail = new AiContact(Pawn) { Position = _alarmFloor, Time = now, Confidence = 1f };
                (_alarmSearch ??= new AiSearch(World, Bot, 1)).Reset();
                return;
            case AlarmStage.Search:
                if (_alarmTrail is not null && SearchRound(_alarmSearch!, _alarmTrail, now, ref plan)) return;
                World.Teams[1].ReleaseSearch(Bot);
                _alarmLookFrom = -1f;
                _alarmStage = AlarmStage.Locks;
                return;
            default:
                if (_alarmLocks.Count == 0)
                {
                    AlarmsSearched++;
                    if (!_callSecond)
                    {
                        World.CloseAlarm(call, found: false);
                    }
                    else
                    {
                        // The merc who went in closes the alarm.
                        call.PairDone = true;
                        call.Second = null;
                    }

                    _call = null;
                    return;
                }

                FVector spot = _alarmLocks[0];
                FVector eyes = spot + new FVector(0f, 0f, AiK.SpyCrouchHeight);
                bool near = NavFollower.Horizontal(Feet - spot) < 260f && World.LineOpen(AiSight.Eye(Pawn), eyes);
                if (_alarmLookFrom < 0f)
                {
                    bool walks = near || MoveTo(spot, now, ref plan, sneak: false);
                    if (OpeningWay) return;
                    if (near || Follower.Arrived || !walks && Follower.Failed) _alarmLookFrom = now;
                    if (World.LineOpen(AiSight.Eye(Pawn), eyes)) LookAtPlace(eyes, ref plan);
                    return;
                }

                if (now - _alarmLookFrom < 0.8f) LookAtPlace(eyes, ref plan);
                else LookRound(now, ref plan, eyes);
                if (now - _alarmLookFrom < AlarmK.LockSeconds) return;
                _alarmLocks.RemoveAt(0);
                _alarmLookFrom = -1f;
                return;
        }
    }

    /// <summary>A spy turned up during the answer, so the alarm did its job.</summary>
    private void AlarmFound()
    {
        if (_call is not { } call) return;
        World.CloseAlarm(call, found: true);
        _call = null;
    }
}
