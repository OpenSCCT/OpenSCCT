using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>
/// A level's doors and hatches as one side can use them (docs/AI.md, "Doors with a sensor"). A door that nothing opens
/// for this side is a wall while it is shut.
/// </summary>
public sealed class SensorDoors
{
    /// <summary>How far in front of a door to look for sensors (uu).</summary>
    private const float ApproachReach = 400f;

    /// <summary>How far inside a sensor's edge a body must be to count as touching it (uu).</summary>
    private const float TouchMargin = 8f;

    /// <summary>Height over the floor of the traces across a door (uu): the middle of a crouched body.</summary>
    private const float LookHeight = 45f;

    /// <summary>A held door open this long (s) is assumed to stay open, and everybody plans through it.</summary>
    private const float StaysOpenSeconds = 10f;

    /// <summary>How long to count on a held door, and the reserve when running to an open one (s).</summary>
    private const float HeldSeconds = 3f, RunReserve = 0.5f;

    /// <summary>One face of a door: the way through it from the side its normal points to.</summary>
    public sealed class Face
    {
        internal readonly List<int> Edges = new();
        internal readonly List<int> Before = new();

        public FVector Normal { get; internal init; }

        /// <summary>The door's middle.</summary>
        public FVector Middle { get; internal init; }

        /// <summary>The edges of the graph that lead into the door from this face.</summary>
        public IReadOnlyList<int> Ways => Edges;

        /// <summary>The nodes those edges start from.</summary>
        public IReadOnlyList<int> Floors => Before;

        /// <summary>The sensors before this face that open the door to this side of the match.</summary>
        public List<Actor> Sensors { get; } = new();

        /// <summary>True when a switch before this face opens the door to this side of the match.</summary>
        public bool Button { get; internal set; }

        /// <summary>The floor nearest to the door where a body touches one of <see cref="Sensors"/>.</summary>
        public FVector Spot { get; internal set; }

        public bool Opens => Sensors.Count > 0;

        /// <summary>True when this side can open the door from here.</summary>
        public bool Usable => Opens || Button;
    }

    /// <summary>A door or a hatch that is shut when the match starts.</summary>
    public sealed class Door(Mover mover, int shutKey, bool switched)
    {
        public Mover Mover { get; } = mover;

        /// <summary>True when a switch that this side of the match may use also opens it.</summary>
        public bool Switched { get; } = switched;

        public List<Face> Faces { get; } = new();

        /// <summary>The graph's jumps that pass through the door.</summary>
        internal readonly List<int> Jumps = new();

        internal bool Counted;
        internal float OpenSince = -1f;

        public bool IsShut => !Mover.bDeleteMe && Mover.CurrentKey == shutKey && !Mover.bInterpolating;

        private readonly string _state = mover.InitialState.ToString();

        /// <summary>True when it stays open after opening until somebody uses it again.</summary>
        internal bool Stays => _state is "TriggerOpenOnceOnly" or "TriggerToggle";

        /// <summary>How long a run to the door may take before it shuts (s). 0 or less when it is shut.</summary>
        public float TimeLeft(float now)
        {
            if (Mover.bDeleteMe) return float.MaxValue;
            if (IsShut || Mover.bInterpolating && !Mover.bOpening || OpenSince < 0f) return 0f;
            return (_state == "TriggerOpenTimed" ? OpenSince + Mover.StayOpenTime - now : HeldSeconds) - RunReserve;
        }

        /// <summary>The face nearest to <paramref name="normal"/>, or null when all face away.</summary>
        public Face? Toward(FVector normal)
        {
            Face? best = null;
            float most = 0.3f;
            foreach (Face face in Faces)
            {
                float along = face.Normal | normal;
                if (along <= most) continue;
                most = along;
                best = face;
            }

            return best;
        }

        /// <summary>True when this side can open it at all.</summary>
        public bool Opens => Faces.Exists(f => f.Opens);
    }

    private readonly List<Door> _doors = new();
    private readonly Dictionary<Mover, Door> _byMover = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<int> _shut = new();

    /// <summary>Reads the level's doors, which must stand as they do when nobody is near.</summary>
    public SensorDoors(NavGraph graph, Level level, DoorEvents events, CollisionWorld world, bool spy, Func<Mover, bool>? cabin = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(world);
        UcClassInfo walker = spy ? SPawnAttaque.UcMeta.Class : SPAWNDEFENSE.UcMeta.Class;
        PawnType type = spy ? PawnType.SPAWNOFFENSE : PawnType.SPAWNDEFENSE;
        var mine = new List<Actor>();
        foreach (Actor actor in level.AllActors<Actor>())
        {
            if (actor is not Mover { bDeleteMe: false } mover || mover is SLift or SLiftDoor || OpensToABump(mover) || cabin?.Invoke(mover) == true) continue;
            mine.Clear();
            foreach (Actor sensor in events.Sensors)
            {
                if (sensor.Event == Name.None || !events.SensorReachesDoor(sensor, mover)) continue;
                if (DoorEvents.Notices(sensor, walker)) mine.Add(sensor);
            }

            var buttons = Switches(events, mover, type);
            var door = new Door(mover, mover.CurrentKey, buttons.Count > 0);
            FindFaces(graph, world, door, mine);
            if (door.Faces.Count == 0) continue;
            if (buttons.Count > 0) FindButtons(graph, door, buttons);
            _doors.Add(door);
            _byMover[mover] = door;
        }
    }

    public IReadOnlyList<Door> Doors => _doors;

    /// <summary>The edges into doors that are shut and do not open to this side from there.</summary>
    public IReadOnlySet<int> ShutEdges => _shut;

    public Door? Of(Mover mover) => _byMover.GetValueOrDefault(mover);

    /// <summary>True for a mover that opens when a pawn walks into it or stands on it.</summary>
    public static bool OpensToABump(Mover door)
    {
        ArgumentNullException.ThrowIfNull(door);
        return door.GetStateName().ToString() is "BumpOpenTimed" or "StandOpenTimed" or "BumpButton";
    }

    /// <summary>Checks the doors again. True when <see cref="ShutEdges"/> changed.</summary>
    public bool Refresh(float now)
    {
        bool changed = false;
        foreach (Door door in _doors)
        {
            if (door.IsShut) door.OpenSince = -1f;
            else if (door.OpenSince < 0f) door.OpenSince = now;
            // A door that shuts by itself is a way only for somebody who gets there in time (DoorAi).
            bool shut = !door.Mover.bDeleteMe && (door.OpenSince < 0f || !door.Stays && now - door.OpenSince < StaysOpenSeconds);
            if (shut == door.Counted) continue;
            door.Counted = shut;
            changed |= door.Jumps.Count > 0;
            foreach (int edge in door.Jumps)
            {
                if (shut) _shut.Add(edge);
                else _shut.Remove(edge);
            }

            foreach (Face face in door.Faces)
            {
                if (face.Usable || face.Edges.Count == 0) continue;
                changed = true;
                foreach (int edge in face.Edges)
                {
                    if (shut) _shut.Add(edge);
                    else _shut.Remove(edge);
                }
            }
        }

        return changed;
    }

    /// <summary>True when the graph's walker, standing on <paramref name="floor"/>, is in the sensor.</summary>
    public static bool Touches(Actor sensor, FVector floor, float radius, float height)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        float reach = sensor.CollisionRadius + radius - TouchMargin;
        FVector away = floor + new FVector(0f, 0f, height) - sensor.Location;
        return away.SizeSquared2D() < reach * reach && MathF.Abs(away.Z) < sensor.CollisionHeight + height - 2f;
    }

    private static List<SInterrupteur> Switches(DoorEvents events, Mover door, PawnType type)
    {
        var found = new List<SInterrupteur>();
        foreach (SInterrupteur button in events.Switches)
        {
            if (!button.bDeleteMe && button.TriggerInteraction is { } entry && ObjectiveNatives.UsableByAllows(entry.UsableBy, type) &&
                events.SwitchReachesDoor(button, door)) found.Add(button);
        }

        return found;
    }

    /// <summary>Marks the faces from which a switch can be reached without passing the door.</summary>
    private static void FindButtons(NavGraph graph, Door door, List<SInterrupteur> buttons)
    {
        var through = new HashSet<int>();
        foreach (Face face in door.Faces) through.UnionWith(face.Edges);
        var near = new List<int>();
        foreach (Face face in door.Faces)
        {
            if (face.Before.Count == 0) continue;
            float[] costs = graph.CostsFrom(face.Before[0], DoorAi.SwitchWalk, badEdges: through);
            foreach (SInterrupteur button in buttons)
            {
                if (NavFollower.Horizontal(button.Location - graph.Node(face.Before[0]).Floor) > DoorAi.SwitchReach) continue;
                // Switches hang at hand or eye height.
                graph.NodesNear(button.Location - new FVector(0f, 0f, SwitchHeight), SwitchArm, near);
                if (!near.Exists(n => float.IsFinite(costs[n]))) continue;
                face.Button = true;
                break;
            }
        }
    }

    /// <summary>Distance at which a floor counts as in front of a switch, and the switch's height (uu).</summary>
    private const float SwitchArm = 160f, SwitchHeight = 80f;

    private static void FindFaces(NavGraph graph, CollisionWorld world, Door door, List<Actor> sensors)
    {
        var shapes = new List<int>();
        world.GetActorColliders(door.Mover, shapes);
        if (shapes.Count == 0) return;
        FVector min = world.GetCollider(shapes[0]).Min, max = world.GetCollider(shapes[0]).Max;
        foreach (int shape in shapes)
        {
            ColliderInfo info = world.GetCollider(shape);
            min = new FVector(MathF.Min(min.X, info.Min.X), MathF.Min(min.Y, info.Min.Y), MathF.Min(min.Z, info.Min.Z));
            max = new FVector(MathF.Max(max.X, info.Max.X), MathF.Max(max.Y, info.Max.Y), MathF.Max(max.Z, info.Max.Z));
        }

        FVector middle = (min + max) * 0.5f;
        float across = (max - min).Size2D() * 0.5f;
        var look = new FVector(0f, 0f, LookHeight);
        var near = new List<int>();
        var seen = new HashSet<int>();
        var into = new HashSet<int>();
        for (float z = min.Z - 100f; z < max.Z + 100f; z += 100f)
        {
            graph.NodesNear(new FVector(middle.X, middle.Y, z), across + (graph.Profile.Spacing * 2f), near);
            foreach (int n in near)
            {
                if (!seen.Add(n)) continue;
                FVector from = graph.Node(n).Floor + look;
                int edge = graph.FirstEdge(n) - 1;
                foreach ((int to, NavEdgeKind kind, _, int link) in graph.EdgesOf(n))
                {
                    edge++;
                    FVector end = graph.Node(to).Floor + look;
                    if (link >= 0 && kind != NavEdgeKind.Jump || Misses(from, end, min, max) ||
                        !world.LineCheck(out FCheckResult hit, null, end, from, default, ETraceFlags.TRACE_Movers) ||
                        !ReferenceEquals(hit.Actor, door.Mover) || hit.Time <= 0f) continue;
                    // A hatch is met from above or below.
                    FVector normal = hit.Normal.Size2D() < 0.3f ? new FVector(0f, 0f, MathF.Sign(hit.Normal.Z))
                        : new FVector(hit.Normal.X, hit.Normal.Y, 0f).SafeNormal();
                    // A node can lie inside the door. A step from it that leads away from the door is not a way in.
                    if (((graph.Node(to).Floor - graph.Node(n).Floor) | normal) >= 0f) continue;
                    Face? face = door.Toward(normal);
                    if (face is null) door.Faces.Add(face = new Face { Normal = normal, Middle = middle });
                    if (link >= 0)
                    {
                        // A jump over the threshold of a wide door. Not a way in while the door is shut, whoever can
                        // open it.
                        door.Jumps.Add(edge);
                        continue;
                    }

                    face.Edges.Add(edge);
                    if (!face.Before.Contains(n)) face.Before.Add(n);
                    into.Add(edge);
                }
            }
        }

        foreach (Face face in door.Faces) FindSensors(graph, world, face, middle, shapes, into, sensors);
    }

    /// <summary>True when the line between two points passes the box on one side.</summary>
    private static bool Misses(FVector a, FVector b, FVector min, FVector max) =>
        MathF.Max(a.X, b.X) < min.X || MathF.Min(a.X, b.X) > max.X || MathF.Max(a.Y, b.Y) < min.Y || MathF.Min(a.Y, b.Y) > max.Y ||
        MathF.Max(a.Z, b.Z) < min.Z || MathF.Min(a.Z, b.Z) > max.Z;

    /// <summary>Searches the floor before the face for every sensor a body there touches.</summary>
    private static void FindSensors(NavGraph graph, CollisionWorld world, Face face, FVector middle, List<int> shapes, HashSet<int> into,
        List<Actor> sensors)
    {
        if (sensors.Count == 0) return;
        float radius = graph.Profile.Radius, height = graph.Profile.StandingHeight;
        var open = new Queue<int>();
        var seen = new HashSet<int>();
        foreach (int n in face.Before)
            if (seen.Add(n)) open.Enqueue(n);

        float nearest = float.MaxValue;
        while (open.TryDequeue(out int n))
        {
            FVector floor = graph.Node(n).Floor;
            float away = NavFollower.Horizontal(floor - middle);
            foreach (Actor sensor in sensors)
            {
                // Nobody can stand in a shut door, so a sensor touched only there does not count for this face.
                if (!Touches(sensor, floor, radius, height) || InDoor(floor)) continue;
                if (!face.Sensors.Contains(sensor)) face.Sensors.Add(sensor);
                if (away >= nearest) continue;
                nearest = away;
                face.Spot = floor;
            }

            int edge = graph.FirstEdge(n) - 1;
            foreach ((int to, _, _, int link) in graph.EdgesOf(n))
            {
                edge++;
                if (link >= 0 || into.Contains(edge) || seen.Contains(to)) continue;
                FVector next = graph.Node(to).Floor;
                if (NavFollower.Horizontal(next - middle) > ApproachReach || ((next - middle) | face.Normal) <= 0f) continue;
                seen.Add(to);
                open.Enqueue(to);
            }
        }

        bool InDoor(FVector floor)
        {
            foreach (int shape in shapes)
                if (world.OverlapsCollider(shape, floor + new FVector(0f, 0f, height), new FVector(radius - 2f, radius - 2f, height - 10f))) return true;
            return false;
        }
    }
}
