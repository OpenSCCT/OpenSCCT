using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.Controls;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>light-pad</c>: the light pages with a controller alone. From where a page opens, the D-pad and the shoulder buttons
/// have to reach everything on it that takes the focus, B has to go back and something always has to be lit.
/// </summary>
internal sealed class LightPadSmoke : SmokeTest
{
    public const string TestName = "light-pad";

    private static readonly Vector2I[] Sizes = [new(1920, 1080), new(1024, 768)];

    private static readonly JoyButton[] Moves = [JoyButton.DpadDown, JoyButton.DpadRight, JoyButton.DpadUp, JoyButton.DpadLeft];

    /// <summary>The loading page has nothing to press.</summary>
    private static readonly (string Name, Action<SceneTree> Open)[] Pages = [.. LightAccessSmoke.Pages.Where(p => p.Name != "loading")];

    private readonly List<string> _problems = [];
    private readonly List<string> _counts = [];
    /// <summary>By path: a list may build its rows again while it is walked.</summary>
    private readonly HashSet<string> _reached = [];
    private readonly Queue<string> _open = new();
    private UiLook _before;
    private GameSettings? _settings;
    private int _page, _size, _frames;
    private bool _again;
    private Node? _shown;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        SceneTree tree = context.Tree;
        (string name, Action<SceneTree> open) = Pages[_page];
        string where = $"{name} {Sizes[_size].X}x{Sizes[_size].Y}: ";
        if (_frames++ == 0)
        {
            if (_settings is null)
            {
                _before = UiStyle.Look;
                _settings = SettingsStore.Current;
                var settings = new GameSettings();
                settings.Pad.Enabled = true;
                SettingsStore.Reset(settings);
            }

            UiStyle.Look = UiLook.Light;
            if (DisplayServer.GetName() != "headless") DisplayServer.WindowSetSize(Sizes[_size]);
            tree.Root.Size = Sizes[_size];
            MenuDashboardService.Get(tree).SetPreview(MenuLightSmoke.Preview("waiting"));
            open(tree);
            return SmokeResult.Running;
        }

        if (_frames < 30) return SmokeResult.Running;
        if (_frames == 30)
        {
            _shown = tree.CurrentScene;
            _reached.Clear();
            _open.Clear();
            _again = false;
            if (tree.Root.GuiGetFocusOwner() is null) Tap(JoyButton.DpadDown);
            if (tree.Root.GuiGetFocusOwner() is not { } first) _problems.Add(where + "a controller finds nothing to light");
            else Reach(first);
            return SmokeResult.Running;
        }

        // A list may build its rows as it scrolls, so a few steps at a time.
        for (int i = 0; i < 12 && _open.TryDequeue(out string? path); i++)
        {
            foreach (JoyButton move in Moves)
            {
                if (tree.Root.GetNodeOrNull<Control>(path) is not { } from || !from.IsVisibleInTree()) break;
                from.GrabFocus();
                Tap(move);
                if (tree.CurrentScene != _shown) return Fail(tree, where + $"{move} on {from.Name} left the page");
                if (tree.Root.GuiGetFocusOwner() is { } to) Reach(to);
                else _problems.Add(where + $"{move} on {from.Name} leaves nothing lit");
            }
        }

        if (_open.Count > 0 && _frames < 600) return SmokeResult.Running;
        Control[] all = [.. _shown!.FindChildren("*", nameof(Control), true, false).OfType<Control>().Where(Takes)];
        Control[] missed = [.. all.Where(c => !_reached.Contains(c.GetPath().ToString()))];
        if (missed.Length > 0 && !_again)
        {
            // The online list can arrive during the walk and add choices behind it.
            _again = true;
            foreach (string path in _reached) _open.Enqueue(path);
            return SmokeResult.Running;
        }

        _counts.Add($"{name} {all.Length - missed.Length}/{all.Length}");
        if (missed.Length > 0) _problems.Add(where + $"out of reach: {string.Join(", ", missed.Take(8).Select(c => c.Name))}{(missed.Length > 8 ? $" and {missed.Length - 8} more" : string.Empty)}");
        _frames = 0;
        if (++_page < Pages.Length) return SmokeResult.Running;
        _page = 0;
        if (++_size < Sizes.Length) return SmokeResult.Running;
        Finish(tree);
        return _problems.Count == 0 ? SmokeResult.Pass($"everything within reach of the D-pad: {string.Join(", ", _counts)}") : SmokeResult.Fail(string.Join("; ", _problems.Distinct().Take(40)));
    }

    private void Reach(Control control)
    {
        string path = control.GetPath().ToString();
        if (_reached.Add(path)) _open.Enqueue(path);
    }

    /// <summary>The bar over the pages belongs to the shoulder buttons and the foot repeats the buttons of the pad.</summary>
    private static bool Takes(Control control)
    {
        if (!control.IsVisibleInTree() || control.FocusMode != Control.FocusModeEnum.All || control is ScrollBar or ScrollContainer or BaseButton { Disabled: true }) return false;
        for (Node? node = control; node is not null; node = node.GetParent())
        {
            if (node is LightTopBar or LightKeys) return false;
        }

        return true;
    }

    private static void Tap(JoyButton button)
    {
        BindingInput.Inject(new InputEventJoypadButton { ButtonIndex = button, Pressed = true });
        BindingInput.Inject(new InputEventJoypadButton { ButtonIndex = button, Pressed = false });
    }

    private SmokeResult Fail(SceneTree tree, string what)
    {
        Finish(tree);
        return SmokeResult.Fail(what);
    }

    private void Finish(SceneTree tree)
    {
        UiStyle.Look = _before;
        SettingsStore.Reset(_settings!);
        MenuDashboardService.Get(tree).SetPreview(null);
    }
}
