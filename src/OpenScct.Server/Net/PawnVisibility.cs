using System;
using System.Runtime.CompilerServices;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Camera;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Physics.Collision;

namespace OpenScct.Server;

/// <summary>
/// Whether an enemy's body can be on a player's screen before the next word of it could arrive (docs/NETCODE.md,
/// "Enemies out of sight"). Only the level's own solid, drawn walls hide anything. Doors, glass, meshes, gas and
/// everything uncertain count as clear, and one clear line from anywhere the player could be by then to anywhere the
/// enemy could be is enough.
/// </summary>
public sealed class PawnVisibility
{
    /// <summary>Enemies this close are always sent, uu.</summary>
    public const float AlwaysWithin = 900f;
    /// <summary>Ticks an enemy goes on being sent after the last clear line.</summary>
    public const int GraceTicks = 60;
    /// <summary>Lines of one pair checked in a tick while none is clear.</summary>
    public const int LinesPerTick = 24;
    /// <summary>Ticks between two looks along a line that was clear.</summary>
    private const int RecheckTicks = 6;
    /// <summary>What passes before a body is back on screen besides the round trip: a full set of checks, the wait for a send and one lost packet.</summary>
    private const float ReactSeconds = 0.45f;
    /// <summary>Faster than any player runs, uu/s; a faster pawn uses its own speed.</summary>
    private const float RunSpeed = 450f;
    private const float MostReach = 900f;
    /// <summary>The third-person camera's distance and a shadow's length are inside these.</summary>
    private const float LeastEyeReach = 220f, LeastBodyReach = 250f;
    private const float WallGap = 6f;
    private const int EyePoints = 19, BodyPoints = 16, Lines = EyePoints * BodyPoints;
    /// <summary>Odd and prime to <see cref="Lines"/>: neighbouring checks look from and to different places.</summary>
    private const int Stride = 119;
    /// <summary>Invisible, masked, translucent, modulated, backdrop, portal and mirror surfaces hide nothing.</summary>
    private const uint SeeThrough = 0x1u | 0x2u | 0x4u | 0x40u | 0x80u | 0x04000000u | 0x08000000u;

    private readonly NetDriver _driver;
    private readonly CollisionWorld _world;
    private readonly ConditionalWeakTable<NetConnection, Eyes> _eyes = new();
    private readonly FVector[] _body = new FVector[BodyPoints];

    public PawnVisibility(NetDriver driver, CollisionWorld world)
    {
        _driver = driver;
        _world = world;
    }

    /// <summary>Lines traced so far.</summary>
    public long LinesTraced { get; private set; }

    private sealed class Eyes
    {
        public readonly FVector[] Points = new FVector[EyePoints];
        public long Tick = -1, MovedTick;
        public FVector At;
        public bool Exposed;
    }

    /// <summary>What is known of one enemy for one player.</summary>
    public struct Pair
    {
        public long ClearTick;
        public int Blocked, Line;
        public uint Epoch;
        public bool Started;
    }

    /// <summary>True when no line has been clear for the whole grace time and the current set of lines is blocked.</summary>
    public bool Hidden(ref Pair pair, SBasePawn pawn, NetConnection connection, long tick)
    {
        if (!pair.Started || pair.Epoch != pawn.NetworkResetId || connection.Actor is not SPlayerController viewer)
        {
            pair = new Pair { Started = true, Epoch = pawn.NetworkResetId, ClearTick = tick };
            return false;
        }

        // A clear line was found a moment ago: nothing to learn before the grace time is well under way.
        bool shown = tick - pair.ClearTick <= GraceTicks;
        if (shown && tick - pair.ClearTick < RecheckTicks) return false;
        Eyes eyes = _eyes.GetOrCreateValue(connection);
        if (eyes.Tick != tick) Look(eyes, viewer, connection, tick);
        if (eyes.Exposed || tick - eyes.MovedTick <= GraceTicks || Exposed(pawn) ||
            (pawn.Location - eyes.At).SizeSquared() < AlwaysWithin * AlwaysWithin)
        {
            Clear(ref pair, tick);
            return false;
        }

        if (Trace(ref pair, eyes, pawn, connection)) Clear(ref pair, tick);
        return tick - pair.ClearTick > GraceTicks && pair.Blocked >= Lines;
    }

    private static void Clear(ref Pair pair, long tick)
    {
        pair.ClearTick = tick;
        pair.Blocked = 0;
    }

    /// <summary>Views and gear that show more than the eye, or from elsewhere, get everything.</summary>
    private void Look(Eyes eyes, SPlayerController viewer, NetConnection connection, long tick)
    {
        bool first = eyes.Tick < 0;
        eyes.Tick = tick;
        eyes.Exposed = true;
        if (viewer.SBPawn is not { bDeleteMe: false, Health: > 0 } pawn || PlayerCalcView.SourceOf(viewer) != PlayerCalcView.EViewSource.Default ||
            pawn.UsedObject is not null || pawn.SelectedGadget is SGadHeartBeatSensor || viewer.PlayerReplicationInfo is null or { bOnlySpectator: true } ||
            PawnVision.SeesPastWalls(pawn) ||
            viewer.ViewTarget is not null && !ReferenceEquals(viewer.ViewTarget, pawn)) { eyes.At = default; eyes.MovedTick = tick; return; }
        FVector at = pawn.Location;
        if (first || (at - eyes.At).SizeSquared() > 40000f) eyes.MovedTick = tick;
        eyes.At = at;
        FVector eye = at + new FVector(0f, 0f, pawn.CollisionHeight * 0.8f);
        if (InSolid(at) || InSolid(eye)) return;
        eyes.Exposed = false;
        float reach = Math.Max(LeastEyeReach, Reach(pawn, connection));
        eyes.Points[0] = eye;
        eyes.Points[1] = at;
        eyes.Points[2] = Step(eye, new FVector(0f, 0f, 120f));
        for (int i = 0; i < 8; i++)
        {
            FVector way = Way(i);
            eyes.Points[3 + i] = Step(eye, way * reach);
            eyes.Points[11 + i] = Step(eye, way * (reach * 0.4f));
        }
    }

    private bool Trace(ref Pair pair, Eyes eyes, SBasePawn pawn, NetConnection connection)
    {
        FVector at = pawn.Location;
        FVector head = at + new FVector(0f, 0f, pawn.CollisionHeight * 0.9f);
        if (InSolid(at)) return true;
        float reach = Math.Max(LeastBodyReach, Reach(pawn, connection));
        _body[0] = head;
        _body[1] = at;
        _body[2] = at - new FVector(0f, 0f, pawn.CollisionHeight * 0.9f);
        _body[3] = Step(head, new FVector(0f, 0f, 150f));
        for (int i = 0; i < 8; i++) _body[4 + i] = Step(at, Way(i) * reach);
        for (int i = 0; i < 4; i++) _body[12 + i] = Step(at, Way(i * 2 + 1) * (reach * 0.4f));
        for (int n = 0; n < LinesPerTick; n++)
        {
            int line = pair.Line;
            if (Sees(eyes.Points[line % EyePoints], _body[line / EyePoints])) return true;
            // The line that was clear comes first next time.
            pair.Line = (line + Stride) % Lines;
            if (pair.Blocked < Lines) pair.Blocked++;
        }
        return false;
    }

    /// <summary>How far someone gets before a word sent now, or one packet later, is on the other screen.</summary>
    private static float Reach(SBasePawn pawn, NetConnection connection)
    {
        float roundTrip = connection.Stats.HasRtt ? connection.Stats.RttMicros * 1e-6f : 0.25f;
        return Math.Min(MostReach, Math.Max(RunSpeed, pawn.Velocity.Size()) * (ReactSeconds + 1.5f * roundTrip));
    }

    /// <summary>Beams, flashes and marks show where walls hide the body; a dead one has nothing to hide.</summary>
    private static bool Exposed(SBasePawn pawn) =>
        pawn.Health <= 0 || pawn.bSpyBulletOn || pawn.CarriedFlag is not null || pawn.bUsingCamNetwork ||
        pawn.Controller is { bFire: not 0 } or { bAltFire: not 0 } || pawn.m_AttackTarget is not null || pawn.m_AttackedBy is not null ||
        pawn is SPAWNDEFENSE merc && (merc.bLaserOn || merc.Torche is { bInUse: true } || merc.TorcheLaser is { bInUse: true });

    private static FVector Way(int eighth) => eighth switch
    {
        0 => new(1f, 0f, 0f), 1 => new(0.70710677f, 0.70710677f, 0f), 2 => new(0f, 1f, 0f), 3 => new(-0.70710677f, 0.70710677f, 0f),
        4 => new(-1f, 0f, 0f), 5 => new(-0.70710677f, -0.70710677f, 0f), 6 => new(0f, -1f, 0f), _ => new(0.70710677f, -0.70710677f, 0f),
    };

    /// <summary>The end of a step, or a little before the wall in its way.</summary>
    private FVector Step(FVector from, FVector by)
    {
        LinesTraced++;
        if (!_world.LineCheck(out FCheckResult hit, null, from + by, from, default, ETraceFlags.TRACE_Level)) return from + by;
        float length = by.Size();
        return from + by * Math.Max(0f, hit.Time - WallGap / length);
    }

    /// <summary>No wall between two places, in one zone.</summary>
    internal bool SameRoom(FVector a, FVector b) =>
        !_world.LineCheck(out _, null, b, a, default, ETraceFlags.TRACE_Level) && _world.GetZoneIndex(a) == _world.GetZoneIndex(b);

    private bool InSolid(FVector at)
    {
        LinesTraced++;
        return _world.LineCheck(out FCheckResult hit, null, at + new FVector(0f, 0f, 1f), at, default, ETraceFlags.TRACE_Level) && hit.Time <= 0f;
    }

    private bool Sees(FVector eye, FVector point)
    {
        LinesTraced++;
        return !_world.LineCheck(out FCheckResult hit, null, point, eye, default, ETraceFlags.TRACE_Level) ||
            hit.Material < 0 || (hit.PolyFlags & SeeThrough) != 0;
    }
}
