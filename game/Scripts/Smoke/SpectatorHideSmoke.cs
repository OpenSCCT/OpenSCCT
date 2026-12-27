using System;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Server;
using OpenScctGame.Hud;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=spectator-hide</c>: the player dies on the host's thread, waits for his respawn on the spectator page
/// and presses the key the page names. The page hides, the same key shows it again, a controller's button does the
/// same, and the respawn shows the HUD whatever the player left. A spy first, then a mercenary.
/// </summary>
public sealed class SpectatorHideSmoke : SmokeTest
{
    public const string TestName = "spectator-hide";
    private static readonly PlaySide[] Sides = [PlaySide.Spy, PlaySide.Merc];
    private PlayRoot? _root;
    private KeyPilot? _keys;
    private int _side;
    private int _phase;
    private ulong _since;
    private SBasePawn? _dead;
    private int _teardown = -1;
    private SmokeResult? _failed;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        if (_teardown >= 0)
        {
            if (++_teardown < 8) return SmokeResult.Running;
            _teardown = -1;
            if (_failed is { } failed) return failed;
            if (++_side == Sides.Length)
                return SmokeResult.Pass("spy and mercenary: the named key and the controller hide the spectator HUD and show it again; a respawn shows it");
        }

        if (_root is null)
        {
            PlayConfig launcher = PlayConfig.FromOptions(context.App.Options);
            _root = PlayRoot.Create(launcher with
            {
                Settings = launcher.Settings with
                {
                    Map = TestRange.Map, Side = Sides[_side], Mode = "Story", Rules = PlayRules.MapSettings,
                    HostMode = PlayHostMode.Thread, Bots = 1,
                },
                Render = true, Hud = true, TicksPerFrame = 0, Pilot = null,
            });
            context.Tree.Root.AddChild(_root);
            _phase = 0;
            _since = Time.GetTicksMsec();
            _dead = null;
            _keys = null;
            return SmokeResult.Running;
        }

        if (_root.LoadError is { } error) return Finish(error);
        if (_root.Session is not { } session || session.LocalController is not { } pc || _root.Hud is not { } hud || _root.Controls is not { } input)
            return SmokeResult.Running;
        if (session.ServerFailure is { } failure) return Finish(failure.Message);
        _keys?.Update();
        string where = $"{Sides[_side]} phase {_phase} in {pc.GetStateName()}";
        if (Waited(90)) return Finish(where + " timed out");
        bool hidden = hud.Snapshot.HideHud;
        bool drawn = hud.Spectator is { Root.Visible: true, Panel.Visible: true };
        string pad = ControlActions.VirtualPrefix + (Sides[_side] == PlaySide.Spy ? "X:ready" : "DpadUp:torch");
        switch (_phase)
        {
            case 0 when TestRange.Walking(pc) && pc.GameReplicationInfo?.bMatchHasBegun == true:
                input.RequireCapture = false;
                input.CapturePointer = false;
                _keys = KeyPilot.Attach(_root);
                _dead = pc.SBPawn;
                Kill(session);
                Next();
                break;
            case 1 when pc.StateNode is SPlayerController.s_MultiSpectating_WhenKilled && _keys!.Ready && Waited(0.7) && drawn:
                if (hidden) return Finish(where + ": the page started hidden");
                Shot(session, "shown");
                if (!_keys.Tap("GadTorcheSwitch")) return Finish(where + ": no key is bound to hide the HUD");
                Next();
                break;
            case 2 when Waited(0.4):
                if (!hidden || drawn) return Finish(where + ": the key did not hide the page");
                Shot(session, "hidden");
                _keys!.Tap("GadTorcheSwitch");
                Next();
                break;
            case 3 when Waited(0.4):
                if (hidden || !drawn) return Finish(where + ": the key did not show the page again");
                input.Key(pad, true);
                input.Key(pad, false);
                Next();
                break;
            case 4 when Waited(0.4):
                if (!hidden || drawn) return Finish(where + ": the controller did not hide the page");
                Next();
                break;
            case 5 when TestRange.Walking(pc) && pc.SBPawn is { Health: > 0 } pawn && !ReferenceEquals(pawn, _dead):
                Next();
                break;
            case 6 when Waited(0.5):
                if (hidden) return Finish(where + ": the respawned player has no HUD");
                Shot(session, "respawned");
                return Finish(null);
        }

        return SmokeResult.Running;
    }

    private bool Waited(double seconds) => Time.GetTicksMsec() - _since > seconds * 1000;

    private static void Kill(PlaySession session)
    {
        Action<ServerHost>? once = null;
        once = host =>
        {
            host.BeforeWorldTick -= once;
            if (session.ServerController is { Pawn: SBasePawn body } pc)
                pc.PawnTakeDamage(1000, null, body.Location, default, SDamageType.SDTBase);
        };
        session.Host.BeforeWorldTick += once;
    }

    private void Next()
    {
        _phase++;
        _since = Time.GetTicksMsec();
    }

    private void Shot(PlaySession session, string label) =>
        TestRange.Shot(_root, TestName, session.TicksRun / 60.0, $"{Sides[_side]} {label}");

    private SmokeResult Finish(string? failure)
    {
        _failed = failure is null ? null : SmokeResult.Fail(failure);
        _teardown = 0;
        _keys?.ReleaseAll();
        _root?.QueueFree();
        _root = null;
        return SmokeResult.Running;
    }
}
