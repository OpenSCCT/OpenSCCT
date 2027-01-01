using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Svm;

namespace OpenScct.Server;

/// <summary>Collision inputs observed by an owner, rather than another pawn's later presentation pose.</summary>
internal sealed class PredictionCollisionFrame
{
    // A gameplay match has four pawns. Keep headroom for more players and moving bases without an unbounded ring.
    private const int Capacity = 128;
    private static readonly ActorClasses s_obstacles = new(static a => a is Pawn or Conveyor or Mover);
    private readonly Pose[] _poses = new Pose[Capacity];
    private int _count;
    public bool Complete { get; private set; } = true;

    /// <summary>True from <see cref="Capture"/> to <see cref="Clear"/>.</summary>
    public bool Captured { get; private set; }

    private struct Pose
    {
        public Actor Actor;
        public FVector Location;
        public FRotator Rotation;
        public float Radius, Height;
        public bool Collide, BlockActors, BlockPlayers;
        // A conveyor's carry is part of the movement input: replay sees the state the server used for that move.
        public bool ConveyorOn;
        public float ConveyorSpeed;

        public static Pose Capture(Actor actor) => new()
        {
            Actor = actor, Location = actor.Location, Rotation = actor.Rotation,
            Radius = actor.CollisionRadius, Height = actor.CollisionHeight,
            Collide = actor.bCollideActors, BlockActors = actor.bBlockActors, BlockPlayers = actor.bBlockPlayers,
            ConveyorOn = actor is Conveyor { bOn: true }, ConveyorSpeed = (actor as Conveyor)?.Speed ?? 0f,
        };

        public readonly void Apply(long serverTick)
        {
            if (Actor.bDeleteMe) return;
            if (Actor is Conveyor conveyor)
            {
                // The server applies a move at or after the conveyor's last change with the replicated (live) state,
                // which this client may not have had when it predicted the move. Earlier moves keep what it saw then.
                if (serverTick < 0 || serverTick < conveyor.ChangeTick)
                {
                    conveyor.bOn = ConveyorOn; conveyor.Speed = ConveyorSpeed;
                }
                return;
            }
            // CollisionWorld synchronizes dynamic brush transforms lazily from these fields. Do not use a move
            // native here: it would shove riders, change zones, or dispatch gameplay on a different actor.
            Actor.Location = Location; Actor.Rotation = Rotation;
            Actor.CollisionRadius = Radius; Actor.CollisionHeight = Height;
            Actor.bCollideActors = Collide; Actor.bBlockActors = BlockActors; Actor.bBlockPlayers = BlockPlayers;
        }
    }

    public void Capture(Pawn owner)
    {
        Clear(); Complete = Captured = true;
        // A base of another class is rare. The whole list is read then, because the order decides what still fits.
        bool otherBase = owner.Base is { bWorldGeometry: false, bStatic: false } carrier && !s_obstacles.Includes(carrier);
        IReadOnlyList<Actor> actors = otherBase ? owner.XLevel.Actors : owner.XLevel.ActorsOf(s_obstacles);
        for (int i = 0; i < actors.Count; i++)
        {
            Actor actor = actors[i];
            if (ReferenceEquals(actor, owner) || actor.bDeleteMe || actor.bWorldGeometry || actor.bStatic ||
                (actor is not Pawn && actor is not Conveyor && !actor.bIsAMover && !ReferenceEquals(actor, owner.Base))) continue;
            if (_count == _poses.Length) { Complete = false; return; }
            _poses[_count++] = Pose.Capture(actor);
        }
    }

    /// <param name="serverTick">The server tick that applies the move being replayed; -1 restores every recorded value.</param>
    public void Apply(long serverTick = -1)
    {
        for (int i = 0; i < _count; i++) _poses[i].Apply(serverTick);
    }

    public void Clear()
    {
        // Release actors that left relevancy; retaining old frame references is limited to the prediction ring.
        for (int i = 0; i < _count; i++) _poses[i] = default;
        _count = 0; Captured = false;
    }

    /// <summary>
    /// Records the actors of <paramref name="other"/> this frame does not hold, as they stand now (a base that is no mover
    /// is recorded only while it carries the owner).
    /// </summary>
    public void AddMissing(PredictionCollisionFrame other)
    {
        for (int i = 0; i < other._count; i++)
        {
            Actor actor = other._poses[i].Actor;
            // Both hold the actors in the level's order, so the two lists nearly always line up.
            if (i < _count && ReferenceEquals(_poses[i].Actor, actor)) continue;
            bool held = false;
            for (int k = 0; k < _count && !held; k++) held = ReferenceEquals(_poses[k].Actor, actor);
            if (!held && !actor.bDeleteMe && _count < Capacity) _poses[_count++] = Pose.Capture(actor);
        }
    }
}
