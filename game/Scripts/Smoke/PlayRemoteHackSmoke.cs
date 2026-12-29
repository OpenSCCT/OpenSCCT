using System;
using System.Globalization;
using Godot;
using OpenScct.Core;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=play-remote-hack</c>: with "Remote hacking" on, the spy walks toward a terminal, hacks it from a
/// distance, crouches, walks sideways, looks through their own eyes, stops and starts again, and takes the terminal
/// (docs/REMOTE-HACKING.md). With SVM_PLAY_SHOTS it saves the window and the spy from the front and the side.
/// </summary>
public sealed class PlayRemoteHackSmoke : PlaySmoke
{
    public const string TestName = "play-remote-hack";

    private SComputerObjectiveTrigger? _terminal;
    private bool _hooked, _driving, _first, _shot;
    private long _ticks;
    private int _saved, _stopPercent = -1, _stopTicks, _most;
    private string _seen = "";
    private SubViewport? _side;
    private Camera3D? _camera;

    public override string Name => TestName;

    protected override int MaxTicks => 9000;

    protected override string MapFor(SmokeContext context) => context.App.Options.PlayMap ?? Map;

    protected override (FVector Location, FRotator Rotation)? StartAtFor(SmokeContext context) => context.App.Options.PlayStartAt;

    protected override (FVector Spot, FVector Face)? Target(SPlayerController pc) => UseSpot(pc, PlaySpySmoke.Terminal);

    protected override SmokeResult? Check(PlayRoot root, ScriptedPilot pilot)
    {
        PlaySession session = root.Session!;
        if (session.LocalPawn is not SPawnAttaque pawn || session.LocalController is not { } pc ||
            session.ServerController is not SPlayerController { Pawn: SPawnAttaque body } server)
        {
            return null;
        }

        if (!_hooked)
        {
            _hooked = true;
            ((STeamAttaquant)server.GameReplicationInfo!.Teams[0]!).RemoteHacking = true;
            var original = session.BeforeClientTick;
            session.BeforeClientTick = (s, tick) =>
            {
                if (_driving || Near(s))
                {
                    _driving = true;
                    Drive(s);
                }
                else
                {
                    original?.Invoke(s, tick);
                }
            };
        }

        if (!_driving)
        {
            return null;
        }

        if (!RemoteHacking.On(pc))
        {
            return SmokeResult.Fail("the rule did not reach the client");
        }

        if (pawn.RemoteHackBlend > 0f || _ticks < 40)
        {
            Side(root, pawn);
        }

        long step = _ticks / (_ticks < 900 ? 30 : 240);
        if (step != _saved)
        {
            _saved = (int)step;
            _shot = true;
        }
        else if (_shot)
        {
            _shot = false;
            SaveShot($"-{Stage(_ticks)}");
            SaveSide();
        }

        _most = Math.Max(_most, _terminal!.GetHackPercent());
        if (body.RemoteHackTarget is not null && !_seen.Contains(Stage(_ticks), StringComparison.Ordinal))
        {
            _seen += Stage(_ticks) + " ";
        }

        if (_ticks is > 700 and < 760)
        {
            _stopPercent = _terminal.GetHackPercent();
            _stopTicks += body.RemoteHackTarget is null && body.RemoteHackBlend <= 0.5f ? 1 : 0;
        }

        if (_terminal.Objective is { ObjectiveTaken: true })
        {
            string told = string.Create(CultureInfo.InvariantCulture, $"taken from {(pawn.Location - _terminal.Location).Size():F0} uu; hacked while {_seen}; stopped at {_stopPercent}% for {_stopTicks}");
            return _stopTicks > 0 && _seen.Contains("stand aside crouch eyes", StringComparison.Ordinal) && body.RemoteHackTarget is null ? SmokeResult.Pass(told) : SmokeResult.Fail(told);
        }

        return _ticks > 6000 ? SmokeResult.Fail($"not taken: {_most}%, hacked while {_seen}, at {pawn.Location}, {(pawn.Location - _terminal.Location).Size():F0} uu, target {RemoteHacking.FindTarget(pc)}") : null;
    }

    private bool Near(PlaySession s)
    {
        if (s.LocalController is not { Pawn: SPawnAttaque pawn } pc)
        {
            return false;
        }

        foreach (SComputerObjectiveTrigger t in pc.XLevel.AllActors<SComputerObjectiveTrigger>())
        {
            if (t.TriggerName.StartsWith(PlaySpySmoke.Terminal, StringComparison.OrdinalIgnoreCase) && RemoteHacking.SpeedTo(pawn, t) >= 0.5f &&
                (t.Location - pawn.Location).Size() < 560f && RemoteHacking.Sees(pawn, Look(pawn, t), t))
            {
                _terminal = t;
                return true;
            }
        }

        return false;
    }

    private static FRotator Look(SPawnAttaque pawn, SComputerObjectiveTrigger t) =>
        (RemoteHacking.PointOf(t) - pawn.Location - new FVector(0f, 0f, pawn.BaseEyeHeight)).Rotation();

    private static string Stage(long tick) => tick switch
    {
        < 60 => "aim",
        < 240 => "stand",
        < 330 => "aside",
        < 520 => "crouch",
        < 640 => "eyes",
        < 760 => "stop",
        _ => "again",
    };

    private void Drive(PlaySession s)
    {
        if (_ticks++ == 0)
        {
            foreach (string key in (string[])["BT_Up", "BT_Down", "BT_Left", "BT_Right", "bUsing", "bCrouch"])
            {
                s.Input.Set(key, false);
            }
        }

        var pawn = (SPawnAttaque)s.LocalPawn!;
        s.LocalController!.SetViewRotation(Look(pawn, _terminal!));
        s.Input.Set("bUsing", _ticks is > 55 and < 60 or > 660 and < 665 or > 780 and < 785);
        s.Input.Set("BT_Right", _ticks is > 240 and < 262);
        s.Input.Set("BT_Left", _ticks is > 285 and < 307);
        s.Input.Set("bCrouch", _ticks is > 340 and < 345);
        bool eyes = _ticks is > 520 and < 640;
        if (eyes != _first)
        {
            _first = eyes;
            s.LocalController!.SetSpyFirstPerson(eyes);
        }
    }

    private void Side(PlayRoot root, SPawnAttaque pawn)
    {
        if (_side is null)
        {
            _side = new SubViewport { Size = new Vector2I(1280, 720), RenderTargetUpdateMode = SubViewport.UpdateMode.Always, DebugDraw = Viewport.DebugDrawEnum.NormalBuffer };
            _camera = new Camera3D { Fov = 40f, Near = 0.2f };
            _side.AddChild(_camera);
            root.AddChild(_side);
            _side.World3D = root.GetViewport().World3D;
            _camera.Current = true;
        }

        FVector f = new FRotator(0, pawn.Rotation.Yaw, 0).Vector();
        // From the front right, then from the front, in turn.
        FVector way = _ticks / 60 % 2 == 0 ? f * 0.7f + new FVector(-f.Y, f.X, 0f) * 0.7f : f;
        FVector look = pawn.Feet + new FVector(0f, 0f, pawn.bIsCrouched ? 55f : 105f);
        _camera!.LookAtFromPosition(UeSpace.ToGodot(look + way * 190f + new FVector(0f, 0f, 20f)), UeSpace.ToGodot(look), Vector3.Up);
    }

    private void SaveSide()
    {
        string? folder = System.Environment.GetEnvironmentVariable("SVM_PLAY_SHOTS");
        if (string.IsNullOrWhiteSpace(folder) || DisplayServer.GetName() == "headless" || _side is null)
        {
            return;
        }

        using Image image = _side.GetTexture().GetImage();
        image.SavePng(System.IO.Path.Combine(folder, $"{Name}-side-{_ticks:D4}-{Stage(_ticks)}.png"));
    }
}
