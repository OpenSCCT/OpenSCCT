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
/// <c>--svm-smoke=spy-light-colours</c>: the camera stands behind the own spy at his dark SteeE spawn, where the lights on his back
/// show, and the spy wears each light in turn, on the Standard and the Fast renderer, in normal, night and thermal vision. White must give the light
/// of the retail green in the same picture. With a window and SVM_PLAY_SHOTS naming a folder (under local/) each is saved.
/// </summary>
public sealed class SpyLightColoursSmoke : SmokeTest
{
    public const string TestName = "spy-light-colours";

    private const int GlowBox = 26, FacePitch = -1500;

    private static readonly (string Name, string? Key)[] s_visions = [("normal", null), ("night", "IK_F1"), ("thermal", "IK_F2")];

    private readonly CosmeticItem?[] _items = [null, CosmeticCatalog.Find("spy.light.white"),
        .. CosmeticCatalog.For(CosmeticSide.Spy, CosmeticSlot.Light).Where(i => i.Kind == CosmeticKind.Hue),
        CosmeticCatalog.Find("spy.light.own#FF80C0"), CosmeticCatalog.Find("spy.light.own#8000FF"), CosmeticCatalog.Find("spy.light.own#0000FF")];
    private readonly string[] _renderers = ["Standard", "Fast"];
    private readonly List<string> _measured = [];
    private PlayRoot? _root;
    private KeyPilot? _keys;
    private string? _oldRenderer;
    private long _stageTick;
    private int _yaw, _stage, _frames, _item, _renderer, _vision, _teardown = -1;
    private bool _tapped;
    private readonly List<double> _lights = [];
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
        if (Ticks > 20 * Sim.Hz && _stage < 3) return Finish(context, SmokeResult.Fail($"stage {_stage} had no result: {pc.GetStateName()} pitch {pc.Rotation.Pitch} vision {pc.RendMap}"));

        Wear(pawn, _items[_item]);
        switch (_stage)
        {
            case 0 when _keys.Ready && Ticks > 90:
                _yaw = pc.Rotation.Yaw + 32768;
                return Next();
            case 1:
                return Aim(pc, FacePitch, _yaw) && Ticks > 90 ? Next() : SmokeResult.Running;
            case 2:
                if (s_visions[_vision].Key is { } key) Tap(key);
                return Ticks > 60 ? Next() : SmokeResult.Running;
            case 3:
                return Colour(context, pawn, pc);
            default:
                return SmokeResult.Running;
        }
    }

    /// <summary>Every colour on both renderers in the current vision, then the next vision.</summary>
    private SmokeResult Colour(SmokeContext context, SBasePawn pawn, SPlayerController pc)
    {
        if (_frames == 0) Use(context, _renderers[_renderer]);
        // A vision mode fades in over game time, which a fast machine draws in many frames.
        if (++_frames < (_item == 0 ? 60 : 14) || Ticks < 3 * Sim.Hz) return SmokeResult.Running;
        string name = $"{_renderers[_renderer]} {(_items[_item] is { Own: true } o ? "Own " + o.Id[^6..] : _items[_item]?.Name ?? "Retail")} {s_visions[_vision].Name}";
        if (_vision > 0 && pc.RendMap is (0 or 5)) return Finish(context, SmokeResult.Fail(name + ": the vision mode did not come on"));
        if (_root!.Pawns?.ViewOf(pawn)?.GoggleGlow is not { Shown: true } glow) return Finish(context, SmokeResult.Fail(name + ": the goggle glow is not drawn"));
        if (DisplayServer.GetName() != "headless")
        {
            using Image image = _root.GetViewport().GetTexture().GetImage();
            double light = GlowLight(image, glow.Model!.Root.GlobalPosition);
            _lights.Add(light);
            _measured.Add(string.Create(CultureInfo.InvariantCulture, $"{name} {light:F4}"));
            Shot(image, name);
        }

        _frames = 0;
        if (++_item < _items.Length) return SmokeResult.Running;
        _item = 0;
        if (_lights.Count == _items.Length)
        {
            double retail = _lights[0], white = _lights[1];
            if (retail <= 0 || Math.Abs((white / retail) - 1) > 0.05) return Finish(context, SmokeResult.Fail($"{name}: White is not as bright as the retail light: {string.Join(" | ", _measured)}"));
            // Thermal and night noise moves a picture by a few hundredths.
            for (int i = 0; i < _items.Length; i++)
                if (_items[i] is { Own: true } own && Math.Abs((_lights[i] / retail) - 1) > 0.08) return Finish(context, SmokeResult.Fail($"{name}: {own.Id} is not as bright as the retail light: {string.Join(" | ", _measured)}"));
        }

        _lights.Clear();
        if (++_renderer < _renderers.Length) return SmokeResult.Running;
        _renderer = 0;
        if (++_vision >= s_visions.Length) return Finish(context, SmokeResult.Pass(string.Join(" | ", _measured)));
        Next();
        _stage = 2;
        return SmokeResult.Running;
    }

    /// <summary>The mean luminance of the picture around the lights.</summary>
    private double GlowLight(Image image, Vector3 glow)
    {
        if (_root!.GetViewport().GetCamera3D() is not { } camera) return 0;
        Vector2 at = camera.UnprojectPosition(glow) * ((Vector2)image.GetSize() / _root.GetViewport().GetVisibleRect().Size);
        double sum = 0;
        int count = 0;
        for (int y = -GlowBox; y <= GlowBox; y++)
        {
            for (int x = -GlowBox; x <= GlowBox; x++)
            {
                int px = (int)at.X + x, py = (int)at.Y + y;
                if (px < 0 || py < 0 || px >= image.GetWidth() || py >= image.GetHeight()) continue;
                Color c = image.GetPixel(px, py);
                sum += LaserColour.Luminance(c.R, c.G, c.B, LaserColour.DisplayPower);
                count++;
            }
        }

        return count == 0 ? 0 : sum / count;
    }

    private static void Wear(Pawn pawn, CosmeticItem? item)
    {
        if (pawn.PlayerReplicationInfo is not { } pri) return;
        CosmeticLook look = CosmeticLook.Default.With(CosmeticSlot.Light, item);
        (pri.SvmLookLow, pri.SvmLookHigh) = look.Split();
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
