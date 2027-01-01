using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScctGame.Options;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Smoke;

/// <summary>
/// A spy on SteeE who wears one colour after the other: starts the scene, turns the view with the mouse and runs the
/// stages. Saves the renderer setting and puts it back.
/// </summary>
public abstract class SpyColoursSmoke : SmokeTest
{
    private protected readonly List<string> _measured = [];
    private protected PlayRoot? _root;
    private protected KeyPilot? _keys;

    /// <summary>The stage, and the frames spent in it.</summary>
    private protected int _stage, _frames;

    private string? _oldRenderer;
    private long _stageTick;
    private bool _tapped;
    private int _teardown = -1;
    private SmokeResult _final;

    private PlaySession Session => _root!.Session!;

    /// <summary>Ticks since the stage began.</summary>
    private protected int Ticks => (int)(Session.TicksRun - _stageTick);

    /// <summary>The first stage that may take longer than 20 s.</summary>
    private protected abstract int LongStage { get; }

    private protected abstract SmokeResult Stage(SmokeContext context, SBasePawn pawn, SPlayerController pc);

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_teardown >= 0) return ++_teardown < 6 ? SmokeResult.Running : _final;
        if (_root is null)
        {
            _oldRenderer = SettingsStore.Current.Renderer;
            Use(context, "Standard");
            PlayConfig launcher = PlayConfig.FromOptions(context.App.Options);
            _root = PlayRoot.Create(launcher with
            {
                Settings = launcher.Settings with
                {
                    Map = "SteeE", Side = PlaySide.Spy, Mode = "Story", Rules = PlayRules.PlayLevel, HostMode = PlayHostMode.Thread, Bots = 0,
                },
                Render = true, Hud = true, TicksPerFrame = 0, Pilot = null,
            });
            context.Tree.Root.AddChild(_root);
            return SmokeResult.Running;
        }

        if (_root.LoadError is { } error) return Finish(context, SmokeResult.Fail("play scene did not load: " + error));
        if (!_root.IsLoaded || _root.Session is not { LocalPawn: { } pawn, LocalController: { } pc } session) return SmokeResult.Running;
        if (session.ServerFailure is { } failure) return Finish(context, SmokeResult.Fail("server failed: " + failure.Message));
        _keys ??= KeyPilot.Attach(_root);
        _keys.Update();
        if (Ticks > 20 * Sim.Hz && _stage < LongStage) return Finish(context, SmokeResult.Fail($"stage {_stage} had no result: {pc.GetStateName()} pitch {pc.Rotation.Pitch} vision {pc.RendMap}"));
        return Stage(context, pawn, pc);
    }

    private protected static void Use(SmokeContext context, string renderer)
    {
        SettingsStore.Current.Renderer = renderer;
        SettingsApplier.ApplyRendering(SettingsStore.Current, context.Tree.Root);
    }

    private protected void Tap(string action)
    {
        if (_tapped || Ticks < 3) return;
        _tapped = true;
        _keys!.Tap(action);
    }

    private protected bool Aim(SPlayerController pc, int pitch, int yaw)
    {
        int up = (short)(pitch - pc.Rotation.Pitch), right = (short)(yaw - pc.Rotation.Yaw);
        if (Math.Abs(up) <= 200 && Math.Abs(right) <= 200) return true;
        _keys!.Look(Math.Clamp(right / KeyPilot.UnitsPerCount, -20f, 20f), Math.Clamp(-up / KeyPilot.UnitsPerCount, -20f, 20f));
        Input.FlushBufferedEvents();
        return false;
    }

    private protected SmokeResult Next()
    {
        _stage++;
        _tapped = false;
        _frames = 0;
        _stageTick = Session.TicksRun;
        return SmokeResult.Running;
    }

    private protected SmokeResult Finish(SmokeContext context, SmokeResult result)
    {
        _final = result;
        _teardown = 0;
        _keys?.ReleaseAll();
        Use(context, _oldRenderer ?? "Automatic");
        _root?.QueueFree();
        _root = null;
        return SmokeResult.Running;
    }
}
