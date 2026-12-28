using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>One floor of a lift: the key the cabin stands at there, where a body stands in it then (its feet), and
/// the graph nodes in front of its doors, the nearest first and one for each side it opens to.</summary>
public sealed record NavLiftStop(int Key, FVector Inside, int[] Landings)
{
    /// <summary>The switches outside that bring the cabin here, each with the node to press it from.</summary>
    public IReadOnlyList<(SInterrupteur Button, int Node)> Calls { get; init; } = [];

    /// <summary>The landing doors while they are shut.</summary>
    internal IReadOnlyList<NavLift.Box> Shut { get; init; } = [];
}

/// <summary>
/// A cabin that carries a pawn between floors: an <see cref="SLift"/>, or a plain <see cref="Mover"/> with a floor to
/// stand on that a switch sends up and down. Its floors and landings are found from its shape once a match
/// (<see cref="Find"/>); where the cabin is and which switches it takes are read when asked.
/// </summary>
public sealed class NavLift
{
    /// <summary>The least height between two floors for a mover to be a lift (uu): less is a step or a table.</summary>
    private const float LeastRise = 130f;
    private const float Sample = 16f;

    /// <summary>How far from the cabin's walls a landing may lie, and how many are kept per floor.</summary>
    private const float LandingReach = 130f;
    private const int MostLandings = 2;

    private const ETraceFlags StaticFlags = ETraceFlags.TRACE_Blocking | ETraceFlags.TRACE_Level | ETraceFlags.TRACE_LevelGeometry |
        ETraceFlags.TRACE_Volumes | ETraceFlags.TRACE_StopAtFirstHit;

    private NavLift(Mover cabin, List<NavLiftStop> stops, List<SInterrupteur> switches)
    {
        Cabin = cabin;
        Stops = stops;
        Switches = switches;
    }

    public Mover Cabin { get; }

    public IReadOnlyList<NavLiftStop> Stops { get; }

    private FVector _middle, _size;

    /// <summary>A floor point in the shaft: under the cabin, or where it would be, at one of the floors.</summary>
    public bool InShaft(FVector floor)
    {
        if (!Over(floor, _middle, _size, 0f)) return false;
        float low = float.MaxValue, high = float.MinValue;
        foreach (NavLiftStop stop in Stops)
        {
            low = MathF.Min(low, stop.Inside.Z);
            high = MathF.Max(high, stop.Inside.Z);
        }

        return floor.Z > low - PitDepth && floor.Z < high + 60f;
    }

    /// <summary>How far under the lowest stop a pit is looked for (uu).</summary>
    private const float PitDepth = 300f;

    /// <summary>Every switch that sends the cabin somewhere.</summary>
    public IReadOnlyList<SInterrupteur> Switches { get; }

    /// <summary>The cabin is between two floors.</summary>
    public bool Moving => Cabin.CurrentKey != Cabin.PreviousKey || Cabin.bInterpolating;

    /// <summary>The cabin moves, or a press is being carried out: its doors shut or open.</summary>
    public bool Busy => Moving || Cabin.bDelaying || Cabin is SLift && !ReferenceEquals(Cabin.StateNode, ActorState.None);

    /// <summary>The floor the cabin stands at or goes to, or -1 while it stops at none of them.</summary>
    public int StopNow
    {
        get
        {
            int key = Cabin is SLift lift && Moving ? lift.DestinationKey : Heading();
            for (int i = 0; i < Stops.Count; i++)
                if (Stops[i].Key == key) return i;
            return -1;
        }
    }

    // A plain mover runs on through its keys to the last one.
    private int Heading() => !Moving || Cabin is SLift ? Cabin.CurrentKey : Cabin.CurrentKey > Cabin.PreviousKey ? Stops[^1].Key : Stops[0].Key;

    /// <summary>Where a body stands in the cabin as it is now (its feet).</summary>
    public FVector InsideNow => Cabin.Location + _inside;

    private FVector _inside;

    /// <summary>Where a body can stand in the cabin, from its origin.</summary>
    private FVector[] _spots = [];
    private float _radius;
    private float _half;

    /// <summary>A spot in the cabin while it stands at <paramref name="stop"/> (feet), for each index below <see cref="SpotCount"/>.</summary>
    public FVector Spot(int stop, int index) => Stops[stop].Inside + _spots[index] - _inside;

    public int SpotCount => _spots.Length;

    /// <summary>The switch is within a body's reach from spot <paramref name="index"/> while the cabin stands at <paramref name="stop"/>.</summary>
    public bool Reaches(int stop, int index, SInterrupteur button) =>
        InReach(button, Spot(stop, index), _half, _radius, Aboard(button) ? Stops[stop].Inside - _inside - Cabin.Location : default);

    /// <summary>The side's switch that sends the cabin from <paramref name="from"/> to <paramref name="to"/> and is pressed from inside, or null.</summary>
    public SInterrupteur? Sender(bool spy, int from, int to, bool now = false)
    {
        foreach (SInterrupteur button in Switches)
        {
            if (!UsableBy(button, spy) || now && button.TriggerInteraction is not { bUsable: true, bInUse: false } ||
                Cabin is SLift && SendsTo(button) != to) continue;
            for (int i = 0; i < _spots.Length; i++)
                if (Reaches(from, i, button)) return button;
        }

        return null;
    }

    internal static bool UsableBy(SInterrupteur button, bool spy) =>
        button.TriggerInteraction is { bHackable: false, bMaintain: false } entry &&
        ObjectiveNatives.UsableByAllows(entry.UsableBy, spy ? PawnType.SPAWNOFFENSE : PawnType.SPAWNDEFENSE);

    private static bool InReach(SInterrupteur button, FVector feet, float half, float radius, FVector shift, float more = 0f)
    {
        if (button.TriggerInteraction is not { } entry) return false;
        FVector body = feet + new FVector(0f, 0f, half) - shift, away = entry.Location - body;
        float reach = MathF.Max(entry.CollisionRadius, entry.ItRadius) + radius - ReachMargin + more;
        return away.SizeSquared2D() < reach * reach && MathF.Abs(away.Z) < MathF.Max(entry.CollisionHeight, entry.ItHeight) + half - ReachMargin &&
            (!entry.bInteractInFront || entry.IsOnFrontSide(body));
    }

    /// <summary>How far inside a switch's reach a body is placed (uu).</summary>
    private const float ReachMargin = 10f;

    /// <summary>The seconds of the ride from floor <paramref name="from"/> to floor <paramref name="to"/>, doors aside.</summary>
    public float RideSeconds(int from, int to) => Cabin.LongestLegTime * Math.Abs(Stops[from].Key - Stops[to].Key);

    /// <summary>True when the switch rides in the cabin.</summary>
    public bool Aboard(SInterrupteur button) => ReferenceEquals(button.Base, Cabin);

    /// <summary>The floor a press of <paramref name="button"/> sends the cabin to from where it stands, or -1.</summary>
    public int SendsTo(SInterrupteur button)
    {
        if (Cabin is SLift lift)
        {
            for (int i = 0; i < Stops.Count; i++)
                if (Stops[i].Key < lift.DoorsAndSwitches.Count && lift.DoorsAndSwitches[Stops[i].Key].Switches.Contains(button)) return i;
            return -1;
        }

        int now = StopNow;
        return now < 0 ? -1 : now == 0 ? Stops.Count - 1 : 0;
    }

    /// <summary>The lifts of the level that a body of the graph's side can stand in and that have a landing on two floors or more.</summary>
    public static List<NavLift> Find(Level level, CollisionWorld world, NavGraph graph, bool spy)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(graph);
        var lifts = new List<NavLift>();
        foreach (Mover mover in level.AllActors<Mover>())
        {
            if (mover.bDeleteMe || mover is SLiftDoor) continue;
            List<int>? keys = KeysOf(mover);
            if (keys is null || !Standing(world, graph.Profile, mover, out List<FVector> spots, out FVector inside, out FVector middle, out FVector half)) continue;
            var stops = new List<NavLiftStop>();
            var doors = new List<int>();
            var leaves = new List<Leaf>();
            OtherMovers(level, world, mover, doors, leaves);
            foreach (int c in doors) world.SetColliderEnabled(c, false);
            try
            {
                foreach (int key in keys)
                {
                    FVector shift = mover.BasePos + mover.KeyPosition(key) - mover.Location;
                    DoorsAt(mover, key, keys, leaves, inside + shift, half, graph.Profile, out List<Box> shut, out List<Box> open);
                    stops.Add(new NavLiftStop(key, inside + shift, Landings(world, graph, inside + shift, middle + shift, shift, half, shut, open)) { Shut = shut });
                }
            }
            finally
            {
                foreach (int c in doors) world.SetColliderEnabled(c, true);
            }

            if (stops.FindAll(s => s.Landings.Length > 0).Count < 2) continue;
            var switches = new List<SInterrupteur>();
            foreach (SInterrupteur button in level.AllActors<SInterrupteur>())
                if (!button.bDeleteMe && mover.Tag != Name.None && button.Event == mover.Tag) switches.Add(button);
            if (switches.Count == 0) continue;
            for (int i = 0; i < stops.Count; i++) stops[i] = stops[i] with { Calls = Calls(world, graph, mover, switches, stops, i, middle, half, spy) };
            lifts.Add(new NavLift(mover, stops, switches)
            {
                _middle = middle, _size = half, _inside = inside - mover.Location, _spots = spots.ConvertAll(s => s - mover.Location).ToArray(),
                _radius = graph.Profile.Radius, _half = graph.Profile.StandingHeight,
            });
        }

        return lifts;
    }

    internal readonly record struct Box(FVector Min, FVector Max)
    {
        public Box At(FVector shift) => new(Min + shift, Max + shift);

        /// <summary>The segment passes within <paramref name="radius"/> of the box, seen from above.</summary>
        public bool Crosses(FVector a, FVector b, float radius)
        {
            float from = 0f, to = 1f;
            return Slab(a.X, b.X, Min.X - radius, Max.X + radius, ref from, ref to) && Slab(a.Y, b.Y, Min.Y - radius, Max.Y + radius, ref from, ref to);
        }

        private static bool Slab(float a, float b, float low, float high, ref float from, ref float to)
        {
            float d = b - a;
            if (MathF.Abs(d) < 0.001f) return a > low && a < high;
            float t0 = (low - a) / d, t1 = (high - a) / d;
            from = MathF.Max(from, MathF.Min(t0, t1));
            to = MathF.Min(to, MathF.Max(t0, t1));
            return from < to;
        }
    }

    /// <summary>A mover that may be a landing door, with the box of its colliders where it is now.</summary>
    private readonly record struct Leaf(Mover Door, Box Now);

    /// <summary>
    /// Where the landing doors of the floor at <paramref name="key"/> are while they are shut and while they are open.
    /// An SLift lists them: key 1 is shut. The doors of a plain lift are the movers right there: open now if the cabin
    /// stands at the floor, shut now if it is away.
    /// </summary>
    private static void DoorsAt(Mover cabin, int key, List<int> keys, List<Leaf> leaves, FVector inside, FVector half, NavProfile body,
        out List<Box> shut, out List<Box> open)
    {
        shut = new List<Box>();
        open = new List<Box>();
        foreach ((Mover door, Box now) in leaves)
        {
            int shutKey, openKey, other = door.CurrentKey == 0 ? door.KeyCount - 1 : 0;
            if (cabin is SLift lift)
            {
                if (key >= lift.DoorsAndSwitches.Count || !lift.DoorsAndSwitches[key].Doors.Contains(door)) continue;
                (shutKey, openKey) = (1, 0);
            }
            else
            {
                float reach = LandingReach + body.Radius;
                if (now.Min.X > inside.X + half.X + reach || now.Max.X < inside.X - half.X - reach || now.Min.Y > inside.Y + half.Y + reach ||
                    now.Max.Y < inside.Y - half.Y - reach || now.Min.Z > inside.Z + 2f * body.StandingHeight || now.Max.Z < inside.Z + body.StepUp) continue;
                bool here = keys[0] == key ? cabin.CurrentKey == 0 : cabin.CurrentKey != 0;
                (shutKey, openKey) = here ? (other, door.CurrentKey) : (door.CurrentKey, other);
            }

            FVector origin = door.KeyPosition(door.CurrentKey);
            shut.Add(now.At(door.KeyPosition(shutKey) - origin));
            open.Add(now.At(door.KeyPosition(openKey) - origin));
        }

        // A door that rises out of the way is over a body's head.
        open.RemoveAll(b => b.Min.Z > inside.Z + 2f * body.StandingHeight || b.Max.Z < inside.Z + body.StepUp);
    }

    /// <summary>The colliders of every mover but the cabin, and those that may be landing doors: they open when it is there.</summary>
    private static void OtherMovers(Level level, CollisionWorld world, Mover cabin, List<int> others, List<Leaf> leaves)
    {
        var colliders = new List<int>();
        foreach (Mover mover in level.AllActors<Mover>())
        {
            if (ReferenceEquals(mover, cabin)) continue;
            colliders.Clear();
            world.GetActorColliders(mover, colliders);
            FVector min = new(float.MaxValue, float.MaxValue, float.MaxValue), max = new(float.MinValue, float.MinValue, float.MinValue);
            foreach (int c in colliders)
            {
                ColliderInfo info = world.GetCollider(c);
                if (!info.Enabled) continue;
                others.Add(c);
                min = new FVector(MathF.Min(min.X, info.Min.X), MathF.Min(min.Y, info.Min.Y), MathF.Min(min.Z, info.Min.Z));
                max = new FVector(MathF.Max(max.X, info.Max.X), MathF.Max(max.Y, info.Max.Y), MathF.Max(max.Z, info.Max.Z));
            }

            if (min.X <= max.X && mover is not SLiftDoor) leaves.Add(new Leaf(mover, new Box(min, max)));
        }
    }

    /// <summary>The keys the cabin stops at, or null when the mover is no lift.</summary>
    private static List<int>? KeysOf(Mover mover)
    {
        var keys = new List<int>();
        if (mover is SLift lift)
        {
            for (int k = 0; k < lift.DoorsAndSwitches.Count; k++) keys.Add(k);
        }
        else
        {
            if (mover.GetStateName().ToString() is not "TriggerToggle") return null;
            keys.Add(0);
            keys.Add(mover.KeyCount - 1);
        }

        float low = float.MaxValue, high = float.MinValue;
        foreach (int k in keys)
        {
            if (mover.KeyRotation(k) != mover.KeyRotation(keys[0])) return null;
            low = MathF.Min(low, mover.KeyPosition(k).Z);
            high = MathF.Max(high, mover.KeyPosition(k).Z);
        }

        return high - low >= LeastRise ? keys : null;
    }

    /// <summary>The middle of the lowest floor of the mover where a standing body fits, as it is placed now.</summary>
    private static bool Standing(CollisionWorld world, NavProfile body, Mover mover, out List<FVector> spots, out FVector inside, out FVector middle, out FVector half)
    {
        spots = new List<FVector>();
        inside = middle = half = default;
        var colliders = new List<int>();
        world.GetActorColliders(mover, colliders);
        FVector min = new(float.MaxValue, float.MaxValue, float.MaxValue), max = new(float.MinValue, float.MinValue, float.MinValue);
        foreach (int c in colliders)
        {
            ColliderInfo info = world.GetCollider(c);
            if (!info.Enabled) continue;
            min = new FVector(MathF.Min(min.X, info.Min.X), MathF.Min(min.Y, info.Min.Y), MathF.Min(min.Z, info.Min.Z));
            max = new FVector(MathF.Max(max.X, info.Max.X), MathF.Max(max.Y, info.Max.Y), MathF.Max(max.Z, info.Max.Z));
        }

        if (min.X > max.X || max.X - min.X < 2f * body.Radius || max.Y - min.Y < 2f * body.Radius) return false;
        half = (max - min) * 0.5f;
        middle = (max + min) * 0.5f;
        float lowest = float.MaxValue;
        var foot = new FVector(4f, 4f, 2f);
        var tall = new FVector(body.Radius, body.Radius, body.StandingHeight);
        for (float x = min.X + body.Radius; x <= max.X - body.Radius; x += Sample)
        for (float y = min.Y + body.Radius; y <= max.Y - body.Radius; y += Sample)
        for (float z = min.Z - 4f; z <= max.Z; z += 48f)
        {
            if (!world.LineCheck(out FCheckResult hit, NavBuilder.CollisionProbe, new FVector(x, y, z), new FVector(x, y, z + 60f), foot, ETraceFlags.TRACE_Movers) ||
                hit.bStartPenetrating || !ReferenceEquals(hit.Actor, mover) || hit.Normal.Z < 0.7f) continue;
            FVector floor = new(x, y, hit.Location.Z - foot.Z);
            if (floor.Z > lowest + 40f || world.PointCheck(out _, NavBuilder.CollisionProbe, floor + new FVector(0f, 0f, body.StandingHeight + 4f), tall,
                    ETraceFlags.TRACE_Movers)) continue;
            lowest = MathF.Min(lowest, floor.Z);
            spots.Add(floor);
            break;
        }

        spots.RemoveAll(s => s.Z > lowest + 40f);
        if (spots.Count == 0) return false;
        FVector sum = default;
        foreach (FVector s in spots) sum += s;
        FVector mean = sum * (1f / spots.Count);
        inside = spots[0];
        foreach (FVector s in spots)
            if ((s - mean).SizeSquared() < (inside - mean).SizeSquared()) inside = s;
        return true;
    }

    /// <summary>
    /// The nodes from which a standing body walks straight into the cabin at one of its floors. The cabin itself is
    /// tested where it stands now, the level at the floor.
    /// </summary>
    private static int[] Landings(CollisionWorld world, NavGraph graph, FVector inside, FVector middle, FVector shift, FVector half,
        List<Box> shut, List<Box> open)
    {
        NavProfile body = graph.Profile;
        var near = new List<int>();
        graph.NodesNear(new FVector(middle.X, middle.Y, inside.Z), half.Size2D() + LandingReach, near);
        near.RemoveAll(n => !graph.Node(n).Standing || MathF.Abs(graph.Node(n).Floor.Z - inside.Z) > body.StepUp + 4f);
        near.Sort((a, b) =>
        {
            int byDistance = (graph.Node(a).Floor - inside).SizeSquared2D().CompareTo((graph.Node(b).Floor - inside).SizeSquared2D());
            return byDistance != 0 ? byDistance : a.CompareTo(b);
        });
        var fits = new List<int>();
        var box = new FVector(body.Radius - 2f, body.Radius - 2f, (2f * body.StandingHeight - body.StepUp) * 0.5f - 2f);
        foreach (int n in near)
        {
            FVector floor = graph.Node(n).Floor;
            // Clear of the cabin and of its doors.
            if (Over(floor, middle, half, body.Radius)) continue;
            FVector lift = new(0f, 0f, body.StepUp + box.Z + 2f), a = floor, b = inside;
            a.Z = b.Z = MathF.Max(floor.Z, inside.Z);
            if (world.LineCheck(out _, NavBuilder.CollisionProbe, b + lift, a + lift, box, StaticFlags) ||
                world.LineCheck(out _, NavBuilder.CollisionProbe, b + lift - shift, a + lift - shift, box, ETraceFlags.TRACE_Movers)) continue;
            fits.Add(n);
        }

        // Clear of the cabin wherever a walk to the place ends, outside the shut doors, on a line past the open ones, as far as the place allows.
        Keep(n => !Over(graph.Node(n).Floor, middle, half, body.Radius + ArrivalSlack));
        Keep(n => shut.Exists(b => b.Crosses(graph.Node(n).Floor, inside, 0f)) && !InDoor(shut, graph.Node(n).Floor, body.Radius));
        Keep(n => !open.Exists(b => b.Crosses(graph.Node(n).Floor, inside, body.Radius - 4f)));
        var landings = new List<int>();
        foreach (int n in fits)
        {
            FVector away = (graph.Node(n).Floor - inside).SafeNormal();
            if (landings.Exists(l => ((graph.Node(l).Floor - inside).SafeNormal() | away) > 0.5f)) continue;
            landings.Add(n);
            if (landings.Count == MostLandings) break;
        }

        return landings.ToArray();

        void Keep(Predicate<int> good)
        {
            if (fits.Exists(good)) fits.RemoveAll(n => !good(n));
        }
    }

    private static bool InDoor(IReadOnlyList<Box> doors, FVector floor, float radius)
    {
        foreach (Box door in doors)
            if (door.Crosses(floor, floor, radius)) return true;
        return false;
    }

    /// <summary>A body on <paramref name="floor"/> would be under or over the cabin, or in its doors.</summary>
    private static bool Over(FVector floor, FVector middle, FVector half, float radius) =>
        MathF.Abs(floor.X - middle.X) < half.X + radius && MathF.Abs(floor.Y - middle.Y) < half.Y + radius;

    /// <summary>The side's switches outside the cabin that bring it to floor <paramref name="stop"/>.</summary>
    private static List<(SInterrupteur, int)> Calls(CollisionWorld world, NavGraph graph, Mover cabin, List<SInterrupteur> switches,
        List<NavLiftStop> stops, int stop, FVector middle, FVector half, bool spy)
    {
        var calls = new List<(SInterrupteur, int)>();
        NavLiftStop at = stops[stop];
        if (at.Landings.Length == 0) return calls;
        NavProfile body = graph.Profile;
        var near = new List<int>();
        foreach (SInterrupteur button in switches)
        {
            if (ReferenceEquals(button.Base, cabin) || !UsableBy(button, spy) || button.TriggerInteraction is not { } entry ||
                cabin is SLift lift && !lift.DoorsAndSwitches[at.Key].Switches.Contains(button)) continue;
            graph.NodesNear(entry.Location - new FVector(0f, 0f, body.StandingHeight), MathF.Max(entry.CollisionRadius, entry.ItRadius) + body.Radius + OneStep, near);
            int best = -1;
            float shortest = float.MaxValue;
            foreach (int n in near)
            {
                FVector floor = graph.Node(n).Floor;
                if (!graph.Node(n).Standing) continue;
                // On a landing's side of the doors and on its level if there is such a place, and in reach without a step.
                float away = float.MaxValue;
                foreach (int l in at.Landings)
                {
                    FVector landing = graph.Node(l).Floor;
                    away = MathF.Min(away, (floor - landing).Size() + 8f * MathF.Abs(floor.Z - landing.Z) + (AnyCrosses(at.Shut, floor, landing) ? CallReach : 0f));
                }

                if (InDoor(at.Shut, floor, body.Radius) || Over(floor, middle, half, body.Radius + ArrivalSlack)) away += CallReach;
                if (!InReach(button, floor, body.StandingHeight, body.Radius, default)) away += 100f;
                if (away >= shortest || away > 2f * CallReach || MathF.Abs(floor.Z - at.Inside.Z) > 100f ||
                    Over(floor, middle, half, body.Radius) ||
                    !InReach(button, floor, body.StandingHeight, body.Radius, default, OneStep) ||
                    world.LineCheck(out FCheckResult hit, NavBuilder.CollisionProbe, entry.Location, floor + new FVector(0f, 0f, body.StandingHeight), default, StaticFlags) &&
                    (hit.Location - entry.Location).Size() > 24f) continue;
                shortest = away;
                best = n;
            }

            if (best >= 0) calls.Add((button, best));
        }

        return calls;
    }

    private static bool AnyCrosses(IReadOnlyList<Box> doors, FVector a, FVector b)
    {
        foreach (Box door in doors)
            if (door.Crosses(a, b, 0f)) return true;
        return false;
    }

    /// <summary>How far from its goal a walk may end (uu).</summary>
    private const float ArrivalSlack = 20f;

    /// <summary>What a step toward a switch adds to a body's reach (uu): the graph has no node at every wall.</summary>
    private const float OneStep = 22f;

    /// <summary>How far from the landing a switch may be that calls the cabin to it (uu).</summary>
    private const float CallReach = 500f;
}
