using System.Collections.Generic;
using System.Globalization;
using System;
using Godot;
using OpenScct.Core.Engine;
using OpenScct.Core;
using OpenScct.Game.Devices;
using OpenScct.Game.Equipment;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScctGame.Controls;
using OpenScctGame.Play.Session;
using OpenScctGame.Play;

namespace OpenScctGame.Smoke;

/// <summary>One play scene of a <see cref="PlayLegSmoke"/>. Step returns null while it runs.</summary>
internal interface IPlayLeg : IDisposable
{
    SmokeResult? Step(SmokeContext context);
}

/// <summary>A smoke test that plays several legs one after the other, each in its own play scene, and stops at the first failure.</summary>
public abstract class PlayLegSmoke(string[] legs) : SmokeTest
{
    private const int TeardownFrames = 6;

    private readonly List<string> _report = [];
    private int _leg;
    private IPlayLeg? _current;
    private int _teardown = -1;
    private SmokeResult? _final;

    private protected abstract IPlayLeg Begin(SmokeContext context, string leg);

    /// <summary>The legs the environment variable names, or <paramref name="all"/> of them.</summary>
    private protected static string[] Legs(string variable, params string[] all) =>
        System.Environment.GetEnvironmentVariable(variable) is { } only && !string.IsNullOrWhiteSpace(only)
            ? only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : all;

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_teardown >= 0)
        {
            if (++_teardown < TeardownFrames)
            {
                return SmokeResult.Running;
            }

            _teardown = -1;
            if (_final is { } done)
            {
                return done;
            }
        }

        if (_current is null)
        {
            _current = Begin(context, legs[_leg]);
            return SmokeResult.Running;
        }

        if (_current.Step(context) is not { } result)
        {
            return SmokeResult.Running;
        }

        _current.Dispose();
        _current = null;
        _teardown = 0;
        if (result.State == SmokeState.Failed)
        {
            _final = SmokeResult.Fail($"{legs[_leg]}: {result.Detail} | done: {string.Join("; ", _report)}");
            return SmokeResult.Running;
        }

        _report.Add(result.Detail);
        if (++_leg >= legs.Length)
        {
            _final = SmokeResult.Pass(string.Join(" || ", _report));
        }

        return SmokeResult.Running;
    }
}

/// <summary>Setup that several play smokes share.</summary>
internal static class PlayLegs
{
    /// <summary>
    /// The nearest wall around the pawn that is as far away at eye height, as the shots need, and the spot
    /// <paramref name="standoff"/> uu in front of it.
    /// </summary>
    public static (FVector Spot, FVector Face)? Wall(SBasePawn pawn, float standoff)
    {
        (FVector Spot, FVector Face)? wall = null;
        float best = float.MaxValue;
        for (int k = 0; k < 16; k++)
        {
            FVector dir = new FRotator(0, k * 4096, 0).Vector();
            FVector start = pawn.Location;
            if (!GadgetWorld.Line(pawn, start + dir * 1500f, start, ETraceFlags.TRACE_World, out FCheckResult hit) || MathF.Abs(hit.Normal.Z) > 0.3f)
            {
                continue;
            }

            FVector eye = start + new FVector(0f, 0f, pawn.EyeHeight);
            if (!GadgetWorld.Line(pawn, eye + dir * 1500f, eye, SGadMultiMinesLauncher.PlaceTraceFlags, out FCheckResult high) ||
                MathF.Abs(high.Normal.Z) > 0.3f || MathF.Abs(FVector.Dist(high.Location, eye) - FVector.Dist(hit.Location, start)) > 8f)
            {
                continue;
            }

            float d = FVector.Dist(hit.Location, start);
            if (d > standoff + 60f && d < best)
            {
                best = d;
                FVector spot = hit.Location - dir * standoff;
                spot.Z = start.Z;
                wall = (spot, hit.Location);
            }
        }

        return wall;
    }

    /// <summary>
    /// A spot <paramref name="distance"/> uu from the merc with a clear line, or a nearer one. Looks in 16 directions,
    /// nearest the view first.
    /// </summary>
    public static FVector? ClearSpot(SBasePawn merc, float distance)
    {
        FVector up = new(0f, 0f, merc.EyeHeight);
        for (float d = distance; d >= 200f; d -= 100f)
        {
            for (int k = 0; k < 16; k++)
            {
                int step = (k + 1) / 2 * ((k & 1) == 0 ? 1 : -1);
                FVector dir = new FRotator(0, merc.Rotation.Yaw + (step * 4096), 0).Vector();
                FVector far = merc.Location + (dir * (d + 120f));
                if (!GadgetWorld.Line(merc, far + up, merc.Location + up, ETraceFlags.TRACE_World, out _) &&
                    !GadgetWorld.Line(merc, far, merc.Location, ETraceFlags.TRACE_World, out _))
                {
                    return merc.Location + (dir * d);
                }
            }
        }

        return null;
    }

    /// <summary>Puts the controller's pawn at a place, standing still. False when it does not fit there.</summary>
    public static bool Place(SPlayerController pc, FVector at, FRotator facing)
    {
        SBasePawn pawn = pc.SBPawn!;
        pawn.Velocity = pawn.Acceleration = default;
        bool moved = MovementNatives.Driver(pawn)?.FarMoveActor(pawn, at) ?? pawn.SetLocation(at);
        pawn.SetBase(null);
        pawn.bJustTeleported = true;
        pawn.Rotation = pc.Rotation = facing;
        pc.Location = pawn.Location;
        return moved;
    }

    /// <summary>
    /// Where <paramref name="pawn"/> stands on the floor under <paramref name="spot"/>, near the merc's own floor. The two
    /// pawns' collision heights differ.
    /// </summary>
    public static FVector OnFloor(FVector spot, SBasePawn pawn, SBasePawn merc)
    {
        float floor = merc.Location.Z - merc.CollisionHeight;
        if (GadgetWorld.Line(merc, new FVector(spot.X, spot.Y, floor - 300f), new FVector(spot.X, spot.Y, floor + 100f), ETraceFlags.TRACE_World, out FCheckResult ground))
        {
            floor = ground.Location.Z;
        }

        return new FVector(spot.X, spot.Y, floor + pawn.CollisionHeight + 1f);
    }
}

/// <summary>What a step of a play leg sees, and the keys it presses as Godot input events.</summary>
internal abstract class PlayLegState(PlaySession session, PlayRoot root, (FVector Spot, FVector Face)? wall)
{
    private readonly HashSet<string> _held = new(StringComparer.OrdinalIgnoreCase);
    private long _aimTick = -1;

    public PlaySession Session { get; } = session;

    /// <summary>The play scene (its pawn views, view model and camera).</summary>
    public PlayRoot Root { get; } = root;

    /// <summary>Frames since the step started.</summary>
    public int Frame { get; set; }

    /// <summary>Client ticks since the step started.</summary>
    public int Ticks { get; set; }

    /// <summary>A value a step keeps for its check.</summary>
    public object? Remember { get; set; }

    /// <summary>The frame a step pressed its key, or -1.</summary>
    public int PressedAt { get; set; } = -1;

    public SPlayerController? PC => Session.LocalController;

    public SBasePawn? Pawn => Session.LocalPawn;

    public SWeaponDefense? Rifle => Pawn?.MyWeapon as SWeaponDefense;

    public int Clip => Rifle?.ClipAmmo ?? -1;

    /// <summary>The spy is in the armed walk (the draw transition is over).</summary>
    public bool Aiming => PC is { } pc && (pc.IsInState("s_PlayerWalkingSt2H") || pc.IsInState("s_PlayerWalkingCr2H"));

    public bool Walking => PC?.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal) == true;

    private Vector2 Center => Root.GetViewport().GetVisibleRect().Size * 0.5f;

    public int ClientCount<T>()
        where T : Actor
    {
        int n = 0;
        foreach (T a in Session.Client.World.Level.AllActors<T>())
        {
            if (!a.bDeleteMe)
            {
                n++;
            }
        }

        return n;
    }

    /// <summary>The client pawn of the other side nearest to <paramref name="spot"/>.</summary>
    public SBasePawn? NearestEnemy(FVector spot)
    {
        SBasePawn? best = null;
        float bestD = float.MaxValue;
        foreach (SBasePawn p in Session.Client.World.Level.AllActors<SBasePawn>())
        {
            float d = FVector.Dist(p.Location, spot);
            if (!p.bDeleteMe && (p is SPawnAttaque) != (Pawn is SPawnAttaque) && d < bestD)
            {
                bestD = d;
                best = p;
            }
        }

        return best;
    }

    public string Detail(string text) => string.Create(CultureInfo.InvariantCulture, $"{text} (tick {Ticks})");

    // ---- keys and mouse ---------------------------------------------------------------------------------------

    /// <summary>Presses <paramref name="ik"/> on frame <paramref name="at"/> of the step and releases it <paramref name="frames"/> frames later.</summary>
    public virtual void Tap(string ik, int at, int frames)
    {
        if (Frame == at)
        {
            Send(ik, true);
        }
        else if (Frame == at + frames)
        {
            Send(ik, false);
        }
    }

    /// <summary>Holds or releases a key, sending only the changes.</summary>
    public void Hold(string ik, bool down)
    {
        if (down != _held.Contains(ik))
        {
            Send(ik, down);
        }
    }

    /// <summary>One key or mouse button event for the IK name, through Godot's input as the window would send it.</summary>
    public void Send(string ik, bool pressed)
    {
        InputEvent? ev = GodotKeys.ToEvent(ik);
        switch (ev)
        {
            case InputEventKey key:
                key.Keycode = key.PhysicalKeycode;
                key.Pressed = pressed;
                break;
            case InputEventMouseButton button:
                button.Pressed = pressed;
                button.Position = Center;
                button.GlobalPosition = Center;
                break;
            default:
                throw new InvalidOperationException("no Godot event for " + ik);
        }

        if (pressed)
        {
            _held.Add(ik);
        }
        else
        {
            _held.Remove(ik);
        }

        Input.ParseInputEvent(ev);
    }

    public void ReleaseAll()
    {
        foreach (string ik in new List<string>(_held))
        {
            Send(ik, false);
        }
    }

    /// <summary>Raw mouse counts (right and down positive), independent of viewport size.</summary>
    public void MouseMove(float dx, float dy)
    {
        var ev = new InputEventMouseMotion { Relative = new Vector2(dx, dy), ScreenRelative = new Vector2(dx, dy), Position = Center };
        Input.ParseInputEvent(ev);

        // Motion is accumulated until the display flushes it, which a headless display never does.
        Input.FlushBufferedEvents();
    }

    /// <summary>Turns the view toward the wall the pilot walked to, with mouse motion (a few pixels a frame).</summary>
    public void FaceWall() => Face(wall is { } w ? w.Face - (Pawn?.Location ?? default) : null);

    /// <summary>Turns the view away from the wall.</summary>
    public void FaceAway() => Face(wall is { } w ? (Pawn?.Location ?? default) - w.Face : null);

    /// <summary>The view is within the turn tolerance of the last facing (yaw and pitch).</summary>
    public bool Facing { get; private set; }

    private void Face(FVector? direction)
    {
        if (PC is not { } pc || Pawn is null || direction is not { } d)
        {
            return;
        }

        int err = (short)(new FVector(d.X, d.Y, 0f).Rotation().Yaw - pc.Rotation.Yaw);
        int pitchErr = (short)(0 - pc.Rotation.Pitch);
        Facing = Math.Abs(err) <= 150 && Math.Abs(pitchErr) <= 600;
        if (!Facing)
        {
            MouseMove(Math.Clamp(err / 60f, -40f, 40f), Math.Clamp(-pitchErr / 60f, -20f, 20f));
        }
    }

    /// <summary>Turns the view toward <paramref name="point"/> with mouse motion; returns the yaw and pitch error left.</summary>
    public (int Yaw, int Pitch) AimAt(FVector point)
    {
        if (PC is not { } pc || Pawn is not { } pawn)
        {
            return (int.MaxValue, int.MaxValue);
        }

        // A merc aims from the eyes with the desired rotation. A spy puts the camera's centre on the point.
        FVector eye = pawn is SPawnAttaque && Session.View.Valid ? Session.View.Location : pawn.Location + new FVector(0f, 0f, pawn.EyeHeight);
        FRotator want = (point - eye).Rotation();
        FRotator have = pawn is SPawnAttaque ? pc.Rotation : pc.MyDesiredRotation;
        int yaw = (short)(want.Yaw - have.Yaw);
        int pitch = (short)(want.Pitch - have.Pitch);
        // At most one move a simulation tick: the error is measured on the last tick's rotation, and the step's check
        // calls this too.
        if ((Math.Abs(yaw) > 60 || Math.Abs(pitch) > 60) && Session.TicksRun != _aimTick)
        {
            _aimTick = Session.TicksRun;
            MouseMove(Math.Clamp(yaw / KeyPilot.UnitsPerCount, -30f, 30f), Math.Clamp(-pitch / KeyPilot.UnitsPerCount, -20f, 20f));
        }

        return (yaw, pitch);
    }
}
