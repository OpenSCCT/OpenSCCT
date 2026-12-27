using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Net.Cosmetics;
using OpenScctGame.Options;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;
using OpenScctGame.Views;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=spy-laser-colours</c>: the spy stands on SteeE with the pistol's laser on the wall beside his spawn and
/// wears each laser colour in turn, on the Standard and the Fast renderer. The view must draw the worn colour, the dot must
/// give at least the light of the retail red dot in the same place, and night and thermal vision must keep the retail laser.
/// With a window and SVM_PLAY_SHOTS naming a folder (under local/) each colour is saved.
/// </summary>
public sealed class SpyLaserColoursSmoke : SmokeTest
{
    public const string TestName = "spy-laser-colours";

    private const int SettleFrames = 14, DotBox = 12;

    private readonly List<(string Renderer, CosmeticItem? Item)> _looks = [.. new[] { "Standard", "Fast" }.SelectMany(renderer =>
        new CosmeticItem?[] { null }.Concat(CosmeticCatalog.For(CosmeticSide.Spy, CosmeticSlot.Laser)).Select(item => (renderer, item)))];
    private readonly List<string> _measured = [];
    private PlayRoot? _root;
    private KeyPilot? _keys;
    private string? _oldRenderer;
    private long _stageTick;
    private int _yaw, _stage, _frames, _look, _teardown = -1;
    private bool _tapped;
    private double _retail;
    private SmokeResult _final;

    public override string Name => TestName;

    private PlaySession Session => _root!.Session!;

    private int Ticks => (int)(Session.TicksRun - _stageTick);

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
        if (Ticks > 20 * Sim.Hz && _stage < 5) return Finish(context, SmokeResult.Fail($"stage {_stage} had no result: {pc.GetStateName()} pitch {pc.Rotation.Pitch} vision {pc.RendMap}"));

        CosmeticItem? item = _stage == 4 ? _looks[_look].Item : CosmeticCatalog.Find("spy.laser.green");
        Wear(pawn, item);
        switch (_stage)
        {
            case 0 when _keys.Ready && Ticks > 90:
                return Next();
            case 1:
                Tap("IK_E");
                return pawn.MyWeapon is SWeaponAttaque { bLaserOn: true } && Ticks > 40 ? Next() : SmokeResult.Running;
            case 2:
                Tap("IK_C");
                return !pawn.bIsCrouched && Ticks > 40 ? Next() : SmokeResult.Running;
            case 3:
                if (_frames++ == 0) _yaw = pc.Rotation.Yaw + 5500; // The wall beside the spawn.
                return Aim(pc, -1500, _yaw) && Ticks > 60 ? Next() : SmokeResult.Running;
            case 4:
                return Colour(context, pawn);
            case 5:
                return Vision(context, pawn, pc, "IK_F1", "night");
            case 6:
                return Vision(context, pawn, pc, "IK_F2", "thermal");
            case 7:
                return Finish(context, SmokeResult.Pass(string.Join(" | ", _measured)));
            default:
                return SmokeResult.Running;
        }
    }

    private SmokeResult Colour(SmokeContext context, SBasePawn pawn)
    {
        (string renderer, CosmeticItem? item) = _looks[_look];
        if (_frames == 0) Use(context, renderer);
        if (++_frames < (item is null ? 60 : SettleFrames)) return SmokeResult.Running;
        string name = renderer + " " + (item?.Name ?? "Retail");
        if (Problem(pawn, item?.Rgb ?? 0) is { } problem) return Finish(context, SmokeResult.Fail(name + ": " + problem));
        if (DisplayServer.GetName() != "headless")
        {
            using Image image = _root!.GetViewport().GetTexture().GetImage();
            double bright = DotBrightness(image);
            if (item is null) _retail = bright;
            _measured.Add(string.Create(CultureInfo.InvariantCulture, $"{name} {bright:F4}"));
            Shot(image, name);
            if (_retail <= 0 || bright < _retail * 0.95) return Finish(context, SmokeResult.Fail($"{name}: the dot is fainter than the retail red one: {string.Join(" | ", _measured)}"));
        }

        _frames = 0;
        return ++_look < _looks.Count ? SmokeResult.Running : Next();
    }

    private SmokeResult Vision(SmokeContext context, SBasePawn pawn, SPlayerController pc, string key, string name)
    {
        Tap(key);
        if (Ticks < 60) return SmokeResult.Running;
        if (pc.RendMap == 0) return Finish(context, SmokeResult.Fail(name + " vision did not come on"));
        if (Problem(pawn, 0) is { } problem) return Finish(context, SmokeResult.Fail(name + " vision: " + problem));
        if (DisplayServer.GetName() != "headless")
        {
            using Image image = _root!.GetViewport().GetTexture().GetImage();
            Shot(image, "Fast Green in " + name + " vision");
        }

        return Next();
    }

    private string? Problem(SBasePawn pawn, uint rgb) =>
        _root!.SpyLasers is not { } lasers || pawn.MyWeapon is not SWeaponAttaque pistol ? "no laser view or pistol"
        : lasers.DotsDrawn == 0 || lasers.BeamsDrawn == 0 ? $"beam or dot not drawn ({lasers.BeamsDrawn}, {lasers.DotsDrawn})"
        : lasers.DrawnColour(pistol) != rgb ? $"drawn in {lasers.DrawnColour(pistol):X6}, not {rgb:X6}" : null;

    /// <summary>The luminance the picture has around the dot, the mean of the box's brightest quarter.</summary>
    private double DotBrightness(Image image)
    {
        if (_root!.GetViewport().GetCamera3D() is not { } camera) return 0;
        Vector2 at = camera.UnprojectPosition(UeSpace.ToGodot(_root.SpyLasers!.DotAt));
        Vector2 scale = (Vector2)image.GetSize() / _root.GetViewport().GetVisibleRect().Size;
        at *= scale;
        var values = new List<double>();
        for (int y = -DotBox; y <= DotBox; y++)
        {
            for (int x = -DotBox; x <= DotBox; x++)
            {
                int px = (int)at.X + x, py = (int)at.Y + y;
                if (px < 0 || py < 0 || px >= image.GetWidth() || py >= image.GetHeight()) continue;
                Color c = image.GetPixel(px, py);
                values.Add(LaserColour.Luminance(c.R, c.G, c.B, LaserColour.DisplayPower));
            }
        }

        return values.Count == 0 ? 0 : values.OrderDescending().Take(values.Count / 4).Average();
    }

    private static void Wear(Pawn pawn, CosmeticItem? item)
    {
        if (pawn.PlayerReplicationInfo is not { } pri) return;
        CosmeticLook look = CosmeticLook.Default.With(CosmeticSlot.Laser, item);
        (pri.SvmLookExtraLow, pri.SvmLookExtraHigh) = ((int)look.Extra, (int)(look.Extra >> 32));
    }

    private static void Use(SmokeContext context, string renderer)
    {
        SettingsStore.Current.Renderer = renderer;
        SettingsApplier.ApplyRendering(SettingsStore.Current, context.Tree.Root);
    }

    private void Tap(string action)
    {
        if (_tapped || Ticks < 3) return;
        _tapped = true;
        _keys!.Tap(action);
    }

    private bool Aim(SPlayerController pc, int pitch, int yaw)
    {
        int up = (short)(pitch - pc.Rotation.Pitch), right = (short)(yaw - pc.Rotation.Yaw);
        if (Math.Abs(up) <= 200 && Math.Abs(right) <= 200) return true;
        _keys!.Look(Math.Clamp(right / KeyPilot.UnitsPerCount, -20f, 20f), Math.Clamp(-up / KeyPilot.UnitsPerCount, -20f, 20f));
        Input.FlushBufferedEvents();
        return false;
    }

    private SmokeResult Next()
    {
        _stage++;
        _tapped = false;
        _frames = 0;
        _stageTick = Session.TicksRun;
        return SmokeResult.Running;
    }

    private static void Shot(Image image, string name)
    {
        string? folder = System.Environment.GetEnvironmentVariable("SVM_PLAY_SHOTS");
        if (string.IsNullOrWhiteSpace(folder)) return;
        System.IO.Directory.CreateDirectory(folder);
        image.SavePng(System.IO.Path.Combine(folder, TestName + "-" + name.Replace(' ', '_') + ".png"));
    }

    private SmokeResult Finish(SmokeContext context, SmokeResult result)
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
