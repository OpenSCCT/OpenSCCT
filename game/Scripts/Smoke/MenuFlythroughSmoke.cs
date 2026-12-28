using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=menu-flythrough</c> (windowed): the map behind the main menu is built only after the menu has been up
/// for a moment, plays, and leaves when it is switched off. Prints the frames of the menu alone, during the build and with
/// the map, with the frame cap off, and saves pictures with <c>SVM_PLAY_SHOTS</c>. <c>SVM_MENU_MAP</c> picks the map.
/// </summary>
public sealed class MenuFlythroughSmoke : SmokeTest
{
    private const double PlaySeconds = 6.0;

    private readonly List<double> _still = [], _building = [], _moving = [];
    private MenuFlythrough? _flythrough;
    private ulong _last, _shown, _begun, _started, _off;
    private bool _saved, _left;
    private ulong _begunAgain;
    private PlayRoot? _round;

    public const string TestName = "menu-flythrough";

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        SceneTree tree = context.Tree;
        ulong now = Time.GetTicksUsec();
        double frame = (now - _last) / 1000.0;
        _last = now;
        if (_shown == 0)
        {
            if (DisplayServer.GetName() == "headless") return SmokeResult.Fail("needs a window");
            MenuFlythrough.InSmoke = true;
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            FrontEnd.ShowMainMenu(tree);
            _shown = now;
            return SmokeResult.Running;
        }

        Engine.MaxFps = 0;
        if (_round is not null) return Leave(context, now);
        _flythrough ??= tree.CurrentScene?.FindChild("Flythrough", true, false) as MenuFlythrough;
        double up = (now - _shown) / 1e6;
        if (_flythrough is null) return up > 5.0 ? SmokeResult.Fail("the menu has no flythrough") : SmokeResult.Running;
        if (_off > 0)
        {
            if (!_left)
            {
                if (_flythrough.Visible) return now - _off > 5_000_000 ? SmokeResult.Fail("switched off but still shown") : SmokeResult.Running;
                _left = true;
                _off = now;
                MenuFlythrough.Switch();
                return SmokeResult.Running;
            }

            return Leave(context, now);
        }

        if (!_flythrough.Playing)
        {
            if (_flythrough.Map is not null)
            {
                if (up < 1.0) return SmokeResult.Fail($"a map was opened {up:F2} s after the menu");
                if (_begun == 0) _begun = now;
                _building.Add(frame);
            }
            else if (up > 0.7) _still.Add(frame);
            return up > 60.0 ? SmokeResult.Fail("no map was shown") : SmokeResult.Running;
        }

        if (_started == 0)
        {
            _started = now;
            GD.Print($"SVM_MENU {_flythrough.Map!.Id} shown {up:F2} s after the menu, built in {(now - _begun) / 1e6:F2} s, longest step {_flythrough.Map.LongestStep}");
            return SmokeResult.Running;
        }

        double played = (now - _started) / 1e6;
        if (played < PlaySeconds)
        {
            _moving.Add(frame);
            return SmokeResult.Running;
        }

        if (!_saved)
        {
            _saved = true;
            MenuPage.Shot(tree.CurrentScene!, "menu-flythrough");
            return SmokeResult.Running;
        }

        MenuFlythrough.Switch();
        _off = now;
        return SmokeResult.Running;
    }

    /// <summary>A round started on the very map that is still being built behind the menu gets its own, whole map.</summary>
    private SmokeResult Leave(SmokeContext context, ulong now)
    {
        double since = (now - _off) / 1e6;
        if (_round is null)
        {
            if (_flythrough!.Playing) return SmokeResult.Fail("the second map was ready before the round could start");
            if (_flythrough.Map is not { } building) return since > 20.0 ? SmokeResult.Fail("switched on again but no map was opened") : SmokeResult.Running;
            if (_begunAgain == 0) _begunAgain = now;
            if (now - _begunAgain < 100_000) return SmokeResult.Running;
            PlayConfig config = PlayConfig.FromOptions(context.App.Options);
            _round = PlayRoot.Enter(context.Tree, config with
            {
                Settings = config.Settings with { Map = building.Id, Side = PlaySide.Spy, Mode = "Story", Rules = PlayRules.PlayLevel, HostMode = PlayHostMode.Thread, Bots = 0 },
            });
            _flythrough = null;
            _off = now;
            return SmokeResult.Running;
        }

        if (_round.Map is not { } map || since < 20.0) return since > 45.0 ? SmokeResult.Fail("the round did not load") : SmokeResult.Running;
        MenuFlythrough.InSmoke = false;
        MenuPage.Shot(context.Tree.Root, "menu-flythrough-round");
        if (map.Stats.StaticNodes == 0) return SmokeResult.Fail("the round's map is empty");
        return SmokeResult.Pass($"still {Text(_still)}; building {Text(_building)}; map {Text(_moving)}; then a round on {map.MapId}");
    }

    private static string Text(List<double> frames)
    {
        if (frames.Count == 0) return "no frames";
        double[] sorted = [.. frames.Order()];
        return $"{sorted.Length} frames, average {sorted.Average():F2} ms, 99% {sorted[(int)(sorted.Length * 0.99)]:F2} ms, longest {sorted[^1]:F2} ms";
    }
}
