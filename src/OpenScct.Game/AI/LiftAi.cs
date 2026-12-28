using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>
/// Rides a lift that a walker's route goes through, as a player does: go to the landing, press the call switch when
/// the cabin is away, wait clear of the doors, step in, press the switch for the floor, stand still, step out. A bot
/// waits a moment for a mate who is about to step in too. A lift that does not come, does not go or is taken away is
/// left out of the side's plans for a while and the route goes another way. A bot found in a cabin (a fight took it
/// off its route there) steps out where the cabin stands before it walks on.
/// </summary>
public sealed class LiftAi
{
    private enum Phase : byte
    {
        None,
        Wait,
        ToSwitch,
        Call,
        StepIn,
        Send,
        Ride,
        StepOut,
    }

    /// <summary>How near to the landing the ride takes the keys over from the walk (uu).</summary>
    private const float LandingReach = 60f;

    /// <summary>What a wait may take beyond the cabin's own way there and back, and how long a step in or out may (s).</summary>
    private const float WaitSlack = 14f, StepSeconds = 5f;

    /// <summary>How long a rider holds the switch for a mate, and how near he must be (s, uu).</summary>
    private const float MateSeconds = 2.5f, MateReach = 350f;

    private const int MostTries = 3;

    private readonly AiController _bot;
    private readonly NavFollower _route;
    private readonly NavFollower _walk;
    private readonly SwitchPress _press;
    private readonly bool _spy;
    private Phase _phase;
    private float _phaseAt;
    private float _startedAt;
    private float _lastTick = -10f;
    private float _calledAt = -10f;
    private NavLiftRide? _ride;
    private int _link;
    private FVector _landing;
    private FVector _exit;
    private FVector _spot;
    private int _tries;
    private bool _inside;

    public LiftAi(AiController bot, NavFollower route, bool spy)
    {
        _bot = bot ?? throw new ArgumentNullException(nameof(bot));
        _route = route ?? throw new ArgumentNullException(nameof(route));
        _spy = spy;
        _walk = new NavFollower(bot.World, spy);
        _press = new SwitchPress(bot);
        _route.RidesLifts = true;
    }

    /// <summary>Rides finished (diagnostics).</summary>
    public int Rides { get; private set; }

    /// <summary>Lifts given up (diagnostics).</summary>
    public int GivenUp { get; private set; }

    public bool Busy => _phase != Phase.None;

    /// <summary>The lift being waited for or ridden, or null.</summary>
    public NavLift? Lift => _phase == Phase.None ? null : _ride?.Lift;

    public string Status => _phase == Phase.None ? "-" : $"{_phase} to {_ride?.To}";

    public void Reset()
    {
        _phase = Phase.None;
        _walk.Clear();
    }

    /// <summary>The bot stands in a cabin, off the graph (a big cabin can stand on floor that has nodes of its own).</summary>
    public bool Aboard => _phase >= Phase.StepIn || CabinUnder() is not null && !OnGraph();

    private bool OnGraph()
    {
        FVector feet = NavFollower.Feet(_bot.Pawn!);
        int node = _route.Graph.NearestNode(feet, 0f, 60f);
        return node >= 0 && NavFollower.Horizontal(_route.Graph.Node(node).Floor - feet) < _route.Graph.Profile.Spacing;
    }

    /// <summary>One tick of the walk: true when the ride owns the keys (the plan is filled).</summary>
    public bool Steer(float now, ref AiPlan plan)
    {
        if (_bot.Pawn is not { Health: > 0 } pawn)
        {
            Reset();
            return false;
        }

        // The brain did something else for a while: whatever was under way is looked at afresh.
        if (_phase != Phase.None && now - _lastTick > 0.5f) Reset();
        _lastTick = now;
        // A door on the way is being opened.
        if (_phase == Phase.None && _bot.Brain?.Doors.Busy == true) return false;
        if (_phase == Phase.None && !(Starts(pawn, now) || CabinUnder() is { } cabin && !OnGraph() && Found(cabin, now))) return false;
        if (_phase is Phase.Wait or Phase.ToSwitch or Phase.Call && !OnRoute())
        {
            Reset();
            return false;
        }

        return Act(pawn, _ride!, now, ref plan);
    }

    // ---- where the ride begins -----------------------------------------------------------------------------------

    private bool Starts(SBasePawn pawn, float now)
    {
        if (pawn.Physics != EPhysics.PHYS_Walking || _route.Failed || _route.Planning || !NextLift(out NavLiftRide? ride) || ride is null) return false;
        NavLink link = _route.Graph.Links[ride.Link];
        if (NavFollower.Horizontal(link.Start - pawn.Location) > LandingReach || MathF.Abs(link.Start.Z - NavFollower.Feet(pawn).Z) > 60f) return false;
        Take(ride, link, now);
        Enter(Phase.Wait, now);
        return true;
    }

    private void Take(NavLiftRide ride, NavLink link, float now)
    {
        _ride = ride;
        _link = ride.Link;
        _landing = link.Start;
        _exit = link.End;
        _startedAt = now;
        _calledAt = -10f;
        _tries = 0;
    }

    /// <summary>A lift is the next step of the route, or the one after it.</summary>
    private bool NextLift(out NavLiftRide? ride)
    {
        ride = null;
        for (int k = _route.NextIndex; k < _route.Path.Count && k <= _route.NextIndex + 1; k++)
        {
            NavStep step = _route.Path[k];
            if (step.Link < 0) continue;
            ride = step.Kind == NavEdgeKind.Lift ? _bot.World.RideOf(_spy, step.Link) : null;
            return ride is not null;
        }

        return false;
    }

    private bool OnRoute() => NextLift(out NavLiftRide? ride) && ride!.Link == _link;

    private NavLift? CabinUnder()
    {
        if (_bot.Pawn is not { } pawn || pawn.Base is not Mover cabin) return null;
        foreach (NavLift lift in _bot.World.Lifts(_spy))
            if (ReferenceEquals(lift.Cabin, cabin) && MathF.Abs(NavFollower.Feet(pawn).Z - lift.InsideNow.Z) < 60f) return lift;
        return null;
    }

    /// <summary>In a cabin without a ride: on to the floor of the last one when it was this lift's, else out where it stands.</summary>
    private bool Found(NavLift lift, float now)
    {
        if (_ride is { } last && ReferenceEquals(last.Lift, lift) && now - _startedAt < 40f)
        {
            Enter(Phase.Ride, now);
            return true;
        }

        int at = lift.StopNow;
        if (at < 0 || lift.Stops[at].Landings.Length == 0) return false;
        _ride = new NavLiftRide(-1, lift, at, at);
        _link = -1;
        _exit = _landing = _route.Graph.Node(lift.Stops[at].Landings[0]).Floor;
        _startedAt = now;
        _tries = 0;
        Enter(Phase.Ride, now);
        return true;
    }

    // ---- acting --------------------------------------------------------------------------------------------------

    private bool Act(SBasePawn pawn, NavLiftRide ride, float now, ref AiPlan plan)
    {
        NavLift lift = ride.Lift;
        float t = now - _phaseAt;
        plan.Keys = default;
        plan.Crouched = false;
        switch (_phase)
        {
            case Phase.Wait:
                if (now - _startedAt > 2f * lift.RideSeconds(ride.From, ride.To) + WaitSlack) return GiveUp(pawn, now);
                if (NavFollower.Horizontal(_landing - pawn.Location) > 14f) Go(pawn, _landing, ref plan);
                else Watch(pawn, lift.Stops[ride.From].Inside, ref plan);
                if (lift.Busy) return true;
                if (lift.StopNow == ride.From)
                {
                    // Shut although it stands here: a door of the room in front of it, locked, or held by something.
                    if (!Open(pawn, _landing, lift.Stops[ride.From].Inside))
                    {
                        if (t > 1f && _bot.Brain?.Doors.OpenBetween(pawn, _landing, lift.Stops[ride.From].Inside, lift.Switches, now) == true)
                        {
                            Reset();
                            return false;
                        }

                        return t < 4f || GiveUp(pawn, now, _bot.Brain?.Doors.Between(pawn, _landing, lift.Stops[ride.From].Inside));
                    }

                    if (!FreeSpot(pawn, ride)) return true;
                    _inside = false;
                    Enter(Phase.StepIn, now);
                    return true;
                }

                // The press before this one is still on its way through a relay.
                if (now - _calledAt < 2f) return true;
                if (++_tries > MostTries || Caller(lift, ride.From, _landing) is not { } call) return t < 3f && _tries <= MostTries || GiveUp(pawn, now);
                if (!_walk.SetGoal(pawn, _route.Graph.Node(call.Node).Floor)) return GiveUp(pawn, now);
                _press.Begin(call.Button, now);
                Enter(Phase.ToSwitch, now);
                return true;

            case Phase.ToSwitch:
            {
                // Somebody else has called it.
                if (lift.Busy || lift.StopNow == ride.From) return Enter(Phase.Wait, now);
                NavCommand c = _walk.Steer(pawn, now, _bot.Controller.Rotation.Yaw & 0xFFFF, sneak: false);
                plan.Keys = c.Keys;
                plan.Yaw = c.Yaw ?? plan.Yaw;
                plan.Tolerance = c.Tolerance;
                plan.Crouched = c.Crouched ?? plan.Crouched;
                if (_walk.Arrived && Caller(lift, ride.From, _landing) is { } button)
                {
                    plan.Keys = default;
                    _press.Begin(button.Button, now);
                    Enter(Phase.Call, now);
                }
                else if (_walk.Failed || _walk.Arrived || t > 8f) return GiveUp(pawn, now);

                return true;
            }

            case Phase.Call:
                if (_press.Tick(now, ref plan) is not { } called) return true;
                if (called) _calledAt = now;
                return Enter(Phase.Wait, now);

            case Phase.StepIn:
                if (lift.Busy || lift.StopNow != ride.From)
                {
                    // It leaves without us, or with us.
                    return Enter(ReferenceEquals(pawn.Base, lift.Cabin) ? Phase.Ride : Phase.Wait, now);
                }

                if (t > StepSeconds) return GiveUp(pawn, now);
                if (!_inside && NavFollower.Horizontal(lift.InsideNow - pawn.Location) < 40f) _inside = true;
                FVector into = _inside || Straight(pawn, _spot) ? _spot : lift.InsideNow;
                if (NavFollower.Horizontal(_spot - pawn.Location) < 12f) Enter(Phase.Send, now, begin: lift);
                else Go(pawn, into, ref plan);
                return true;

            case Phase.Send:
                if (lift.Busy) return Enter(Phase.Ride, now);
                if (MateComing(pawn, ride) && now - _startedAt < 60f && t < MateSeconds)
                {
                    Begin(lift, now);
                    return true;
                }

                if (_press.Tick(now, ref plan) is not { } sent) return true;
                if (!sent && ++_tries > MostTries) return GiveUp(pawn, now);
                return Enter(Phase.Ride, now);

            case Phase.Ride:
                // Still: a step in a moving cabin can catch the wall.
                if (lift.Busy)
                {
                    _phaseAt = now;
                    return true;
                }

                if (!ReferenceEquals(pawn.Base, lift.Cabin))
                {
                    if (t < 1f) return true;
                    Reset();
                    return false;
                }

                if (lift.StopNow == ride.To) return Enter(Phase.StepOut, now);
                if (t < 1.5f) return true;
                if (++_tries > MostTries || lift.StopNow < 0 || lift.Sender(_spy, lift.StopNow, ride.To, now: true) is null) return GiveUp(pawn, now);
                _ride = ride with { From = lift.StopNow };
                Aim(pawn, _ride);
                Enter(Phase.StepIn, now);
                _inside = true;
                return true;

            case Phase.StepOut:
                if (ReferenceEquals(pawn.Base, lift.Cabin) && lift.Busy) return Enter(Phase.Ride, now);
                if (NavFollower.Horizontal(_exit - pawn.Location) < 20f)
                {
                    Rides++;
                    _phase = Phase.None;
                    _ride = null;
                    _route.LinkPassed(pawn, _link);
                    return false;
                }

                if (t > StepSeconds)
                {
                    // A shut door, or somebody in the way: another way out of the cabin, or another ride.
                    if (++_tries > MostTries) return GiveUp(pawn, now);
                    Enter(Phase.Ride, now);
                    return true;
                }

                FVector middle = lift.InsideNow;
                bool straight = !ReferenceEquals(pawn.Base, lift.Cabin) || Straight(pawn, _exit);
                if (!straight && !Open(pawn, middle, _exit)) return true;
                Go(pawn, straight ? _exit : middle, ref plan);
                return true;
        }

        return false;
    }

    private void Watch(SBasePawn pawn, FVector point, ref AiPlan plan)
    {
        plan.Yaw = NavFollower.YawTo(pawn.Location, point);
        plan.Tolerance = 65536;
    }

    private static void Go(SBasePawn pawn, FVector point, ref AiPlan plan)
    {
        plan.Yaw = NavFollower.YawTo(pawn.Location, point);
        plan.Tolerance = 5000;
        plan.Keys.BT_Up = 1;
        plan.Keys.FastSpeed = NavFollower.Horizontal(point - pawn.Location) > 60f;
    }

    /// <summary>The side's switch nearest to the landing that takes a press now, with the node to press it from.</summary>
    private (SInterrupteur Button, int Node)? Caller(NavLift lift, int stop, FVector landing)
    {
        (SInterrupteur, int)? found = null;
        float best = float.MaxValue;
        foreach ((SInterrupteur button, int node) in lift.Stops[stop].Calls)
        {
            float away = (_route.Graph.Node(node).Floor - landing).SizeSquared();
            if (button.TriggerInteraction is not { bUsable: true, bInUse: false } || away >= best) continue;
            best = away;
            found = (button, node);
        }

        return found;
    }

    /// <summary>No mover stands between two floor points: the doors are open. An open leaf at the side does not count.</summary>
    private bool Open(SBasePawn pawn, FVector a, FVector b) => !Hits(pawn, a, b, 8f, ETraceFlags.TRACE_Movers);

    /// <summary>The body gets to a point of the same floor in a straight line.</summary>
    private bool Straight(SBasePawn pawn, FVector to) => !Hits(pawn, NavFollower.Feet(pawn), to, pawn.CollisionRadius - 2f,
        ETraceFlags.TRACE_Movers | ETraceFlags.TRACE_Blocking | ETraceFlags.TRACE_Level | ETraceFlags.TRACE_LevelGeometry | ETraceFlags.TRACE_Volumes);

    private bool Hits(SBasePawn pawn, FVector a, FVector b, float radius, ETraceFlags flags)
    {
        var chest = new FVector(0f, 0f, 95f);
        return _bot.World.Collision.LineCheck(out _, pawn, b + chest, a + chest, new FVector(radius, radius, 30f), flags | ETraceFlags.TRACE_StopAtFirstHit);
    }

    /// <summary>A place in the cabin that nobody stands on, within reach of the switch if there is one.</summary>
    private bool FreeSpot(SBasePawn pawn, NavLiftRide ride)
    {
        NavLift lift = ride.Lift;
        SInterrupteur? button = lift.Sender(_spy, ride.From, ride.To, now: true) ?? lift.Sender(_spy, ride.From, ride.To);
        float best = float.MaxValue;
        for (int i = 0; i < lift.SpotCount; i++)
        {
            FVector spot = lift.Spot(ride.From, i);
            float score = NavFollower.Horizontal(spot - lift.InsideNow) + (button is not null && lift.Reaches(ride.From, i, button) ? 0f : 1000f);
            if (score >= best || Taken(pawn, spot)) continue;
            best = score;
            _spot = spot;
        }

        return best < float.MaxValue;
    }

    private void Aim(SBasePawn pawn, NavLiftRide ride)
    {
        if (!FreeSpot(pawn, ride)) _spot = ride.Lift.InsideNow;
    }

    private bool Taken(SBasePawn pawn, FVector spot)
    {
        foreach (SBasePawn other in _bot.World.Level.DynamicActors<SBasePawn>())
            if (!ReferenceEquals(other, pawn) && !other.bDeleteMe && other.Health > 0 && MathF.Abs(other.Location.Z - spot.Z) < 200f &&
                NavFollower.Horizontal(other.Location - spot) < pawn.CollisionRadius + other.CollisionRadius + 4f) return true;
        return false;
    }

    /// <summary>A mate is on his way into the same cabin.</summary>
    private bool MateComing(SBasePawn pawn, NavLiftRide ride)
    {
        foreach (AiController mate in _bot.World.Bots)
        {
            if (ReferenceEquals(mate, _bot) || mate.Team != _bot.Team || mate.Pawn is not { Health: > 0 } body || mate.Brain?.Lifts is not { } his ||
                !ReferenceEquals(his.Lift, ride.Lift) || his._ride!.From != ride.From || his._ride.To != ride.To ||
                his._phase is not (Phase.Wait or Phase.StepIn) || (body.Location - pawn.Location).Size() > MateReach) continue;
            return true;
        }

        return false;
    }

    private bool Enter(Phase phase, float now, NavLift? begin = null)
    {
        _phase = phase;
        _phaseAt = now;
        if (begin is not null) Begin(begin, now);
        return true;
    }

    private void Begin(NavLift lift, float now)
    {
        if (lift.Sender(_spy, _ride!.From, _ride.To, now: true) is { } button) _press.Begin(button, now);
    }

    /// <summary>Another way: the lift is left out of the side's plans for a while. A rider gets out first.</summary>
    private bool GiveUp(SBasePawn pawn, float now, Mover? door = null)
    {
        NavLift lift = _ride!.Lift;
        _bot.Events.Add(now, $"lift given up ({_phase}) at {lift.StopNow}, {_ride.From} to {_ride.To}");
        GivenUp++;
        if (door is not null) _bot.World.MarkShutLift(_spy, lift, door);
        else _bot.World.MarkBadLift(_spy, lift);
        _ride = null;
        _phase = Phase.None;
        _walk.Clear();
        _route.Resume();
        if (!ReferenceEquals(pawn.Base, lift.Cabin)) _route.Replan(pawn);
        return false;
    }
}
