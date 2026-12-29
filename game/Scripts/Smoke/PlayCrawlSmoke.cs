using System;
using System.Globalization;
using Godot;
using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScct.Game.Svm;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=play-crawl --svm-maps=&lt;folder&gt;</c>: the spy at the keys crouches before the map's first crawlspace,
/// crawls through it and gets up behind it (docs/CRAWLSPACES.md). With SVM_PLAY_SHOTS it saves the window in third and
/// first person, and the crawling body from the side.
/// </summary>
public sealed class PlayCrawlSmoke : PlaySmoke
{
    public const string TestName = "play-crawl";

    private CrawlSpace? _space;
    private bool _hooked;
    private bool _crouched;
    private long _ticks;
    private int _crawled;
    private int _after;
    private SubViewport? _side;
    private Camera3D? _camera;

    public override string Name => TestName;

    // The synthetic box from --svm-maps=<folder>, with a crawlspace added to it. --svm-play=<map> and --start-at pick another.
    protected override string Map => "TestBox";

    protected override string MapFor(SmokeContext context) => context.App.Options.PlayMap ?? Map;

    protected override (FVector Location, FRotator Rotation)? StartAtFor(SmokeContext context) => context.App.Options.PlayStartAt;

    protected override int MaxTicks => 6000;

    protected override (FVector Spot, FVector Face)? Target(SPlayerController pc)
    {
        if (pc.XLevel.GetService<CrawlField>() is not { Spaces: [var first, ..] } || pc.Pawn is not { } pawn)
        {
            return null;
        }

        _space = first;
        float side = first.Local(pawn.Location).X > 0f ? 1f : -1f;
        return (first.At(side * (first.Length * 0.5f + 110f)), first.Location);
    }

    protected override SmokeResult? Check(PlayRoot root, ScriptedPilot pilot)
    {
        PlaySession session = root.Session!;
        if (session.LocalPawn is not { } pawn || session.LocalController is not { } pc)
        {
            return null;
        }

        if (pc.XLevel.GetService<CrawlField>() is null)
        {
            return SmokeResult.Fail($"{Map} has no crawlspace");
        }

        if (!_hooked)
        {
            _hooked = true;
            var original = session.BeforeClientTick;
            session.BeforeClientTick = (s, tick) =>
            {
                if (_space is { } space && s.LocalPawn is { } p && MathF.Abs(space.Local(p.Location).X) < space.Length * 0.5f + 150f || _ticks > 0)
                {
                    Drive(s);
                }
                else
                {
                    original?.Invoke(s, tick);
                }
            };
        }

        if (pawn.IsCrawling)
        {
            _crawled++;
            Side(root, pawn);
            if (_crawled % 2 == 0)
            {
                SaveShot(pc.SpyFirstPersonActive ? "-first" : "-third");
                SaveSide();
            }

            pc.SetSpyFirstPerson(_crawled is > 5 and < 9);
        }

        if (_crawled == 0 || pawn.IsCrawling)
        {
            return null;
        }

        // The server is a few ticks behind the owner's prediction.
        if (++_after < 3)
        {
            return null;
        }

        SaveShot("-out");
        return pawn.bIsCrouched && session.ServerController?.Pawn is SBasePawn { IsCrawling: false }
            ? SmokeResult.Pass(string.Create(CultureInfo.InvariantCulture, $"crawled for {_crawled} frames, out at {pawn.Location}"))
            : SmokeResult.Fail($"out at {pawn.Location}, crouched {pawn.bIsCrouched}, on the server {session.ServerController?.Pawn?.Location} crawling {(session.ServerController?.Pawn as SBasePawn)?.IsCrawling}");
    }

    private int _heading;

    private void Drive(PlaySession s)
    {
        if (_ticks++ == 0)
        {
            FVector way = _space!.Local(s.LocalPawn!.Location).X > 0f ? -_space.Axis : _space.Axis;
            _heading = way.Rotation().Yaw;
            foreach (string key in (string[])["BT_Up", "BT_Down", "BT_Left", "BT_Right", "bUsing"])
            {
                s.Input.Set(key, false);
            }
        }

        s.LocalController!.SetViewRotation(new FRotator(-1500, _heading, 0));
        s.Input.Set("bCrouch", !_crouched && _ticks is > 60 and < 65);
        _crouched |= s.LocalPawn!.bIsCrouched;
        s.Input.Set("BT_Up", _ticks > 150);
    }

    private void Side(PlayRoot root, SBasePawn pawn)
    {
        if (_side is null)
        {
            _side = new SubViewport { Size = new Vector2I(1280, 720), RenderTargetUpdateMode = SubViewport.UpdateMode.Always, DebugDraw = Viewport.DebugDrawEnum.NormalBuffer };
            _camera = new Camera3D { Fov = 45f, Near = 1.8f };
            _side.AddChild(_camera);
            root.AddChild(_side);
            _side.World3D = root.GetViewport().World3D;
            _camera.Current = true;
        }

        FVector forward = new FRotator(0, pawn.Rotation.Yaw, 0).Vector();
        // Square to him, from outside the space: the near plane cuts its wall away.
        FVector eye = pawn.Feet + new FVector(-forward.Y, forward.X, 0f) * 230f + new FVector(0f, 0f, 35f);
        _camera!.LookAtFromPosition(UeSpace.ToGodot(eye), UeSpace.ToGodot(pawn.Feet + new FVector(0f, 0f, 35f)), Vector3.Up);
    }

    private void SaveSide()
    {
        string? folder = System.Environment.GetEnvironmentVariable("SVM_PLAY_SHOTS");
        if (string.IsNullOrWhiteSpace(folder) || DisplayServer.GetName() == "headless" || _side is null || _crawled < 3)
        {
            return;
        }

        using Image image = _side.GetTexture().GetImage();
        image.SavePng(System.IO.Path.Combine(folder, $"{Name}-side-{_crawled:D3}.png"));
    }
}
