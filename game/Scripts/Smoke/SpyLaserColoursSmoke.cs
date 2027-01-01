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
/// <c>--svm-smoke=spy-laser-colours</c>: every laser colour on the Standard and Fast renderers. The worn colour must be
/// drawn, the dot must give at least the light of the retail red one, and night and thermal vision must keep the retail
/// laser. SVM_PLAY_SHOTS saves each colour.
/// </summary>
public sealed class SpyLaserColoursSmoke : SpyColoursSmoke
{
    public const string TestName = "spy-laser-colours";

    private const int SettleFrames = 14, DotBox = 12;

    private readonly List<(string Renderer, CosmeticItem? Item)> _looks = [.. new[] { "Standard", "Fast" }.SelectMany(renderer =>
        new CosmeticItem?[] { null }.Concat(CosmeticCatalog.For(CosmeticSide.Spy, CosmeticSlot.Laser)).Select(item => (renderer, item)))];
    private int _yaw, _look;
    private double _retail;

    public override string Name => TestName;

    private protected override int LongStage => 5;

    private protected override SmokeResult Stage(SmokeContext context, SBasePawn pawn, SPlayerController pc)
    {
        CosmeticItem? item = _stage == 4 ? _looks[_look].Item : CosmeticCatalog.Find("spy.laser.green");
        Wear(pawn, item);
        switch (_stage)
        {
            case 0 when _keys!.Ready && Ticks > 90:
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
            Picture(_root, TestName + "-" + name);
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
            Picture(_root, TestName + "-" + "Fast Green in " + name + " vision");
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
}
