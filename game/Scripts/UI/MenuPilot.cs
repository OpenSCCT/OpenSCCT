using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace OpenScctGame.UI;

/// <summary>
/// Drives the front end with real input events for the menu smokes (docs/TESTING-PLAY.md). Popups need
/// <see cref="Viewport.PushInput"/>. Waits <see cref="SettleFrames"/> frames after each action. Headless, the root
/// viewport is 64 x 64 until the pilot sets it to 1280 x 720.
/// </summary>
public sealed class MenuPilot
{
    /// <summary>Frames to wait after an action.</summary>
    public const int SettleFrames = 4;

    private readonly SceneTree _tree;
    private readonly List<string> _log = new();
    private int _wait;

    public MenuPilot(SceneTree tree)
    {
        _tree = tree ?? throw new ArgumentNullException(nameof(tree));
        if (DisplayServer.GetName() == "headless")
        {
            tree.Root.Size = new Vector2I(1280, 720);
        }
    }

    /// <summary>True while it waits after an action.</summary>
    public bool Busy => _wait > 0;

    /// <summary>Every action in order, for the smoke's report.</summary>
    public IReadOnlyList<string> Log => _log;

    public int Clicks { get; private set; }

    /// <summary>Call once per frame.</summary>
    public void Update()
    {
        if (_wait > 0)
        {
            _wait--;
        }
    }

    /// <summary>The first visible control with this name under <paramref name="root"/> or the current scene.</summary>
    public T? Find<T>(string name, Node? root = null)
        where T : Control
    {
        root ??= _tree.CurrentScene;
        if (root is null)
        {
            return null;
        }

        foreach (Node n in root.FindChildren(name, nameof(Control), recursive: true, owned: false))
        {
            if (n is T c && c.IsVisibleInTree())
            {
                return c;
            }
        }

        return null;
    }

    /// <summary>The first visible button whose text is <paramref name="text"/>.</summary>
    public BaseButton? FindButton(string text, Node? root = null)
    {
        root ??= _tree.CurrentScene;
        if (root is null)
        {
            return null;
        }

        foreach (Node n in root.FindChildren("*", nameof(Button), recursive: true, owned: false))
        {
            if (n is Button b && b.IsVisibleInTree() && string.Equals(b.Text, text, StringComparison.Ordinal))
            {
                return b;
            }
        }

        return null;
    }

    /// <summary>Clicks the middle of a control (a button, a check box, an edit box to focus it).</summary>
    public bool Click(Control? control, string what)
    {
        if (control is null || !control.IsVisibleInTree())
        {
            _log.Add("cannot click " + what + ": not shown");
            return false;
        }

        if (!ScrollIntoView(control))
        {
            return false;
        }

        return ClickAt(control.GetGlobalTransformWithCanvas() * (control.Size * 0.5f), what, control.GetViewport());
    }

    /// <summary>Opens a dropdown, moves through its options with arrow keys and confirms with Enter.</summary>
    public bool Choose(OptionButton? choice, int index, string what)
    {
        if (choice is null || !choice.IsVisibleInTree() || index < 0 || index >= choice.ItemCount) return false;
        PopupMenu popup = choice.GetPopup();
        if (!popup.Visible)
        {
            if (choice.Selected == index) return true;
            Click(choice, what);
            return false;
        }
        int focused = popup.GetFocusedItem();
        _log.Add($"choose {what}: popup row {focused}, selected {choice.Selected}, target {index}");
        Key(focused == index ? Godot.Key.Enter : focused < index ? Godot.Key.Down : Godot.Key.Up);
        return false;
    }

    /// <summary>Types a number and confirms it through the spin box's editor.</summary>
    public bool TypeNumber(SpinBox? number, int value, string what)
    {
        if (number is null || !number.IsVisibleInTree()) return false;
        if (Math.Abs(number.Value - value) < 0.001) return true;
        if (Type(number.GetLineEdit(), value.ToString(CultureInfo.InvariantCulture), what)) Key(Godot.Key.Enter);
        return false;
    }

    /// <summary>Scrolls until the control shows. False when it had to: click on a later frame.</summary>
    public bool ScrollIntoView(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        for (Node? n = control.GetParent(); n is not null; n = n.GetParent())
        {
            // A popup is its own Viewport with its own coordinates. Scroll containers above it do not clip it.
            if (n is Viewport) break;
            if (n is ScrollContainer scroll)
            {
                Rect2 view = scroll.GetGlobalRect();
                Rect2 r = control.GetGlobalRect();
                if (r.Position.Y < view.Position.Y || r.End.Y > view.End.Y)
                {
                    scroll.EnsureControlVisible(control);
                    _log.Add("scroll to " + control.Name);
                    _wait = SettleFrames;
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Clicks a slider at <paramref name="value"/>: ratio = (x - grabber / 2) / (width - grabber).</summary>
    public bool ClickSliderAt(HSlider? slider, double value, string what)
    {
        if (slider is null)
        {
            _log.Add("cannot click " + what + ": not shown");
            return false;
        }

        double ratio = (value - slider.MinValue) / (slider.MaxValue - slider.MinValue);
        float grabber = slider.GetThemeIcon("grabber").GetWidth();
        float width = slider.Size.X;
        return ClickSlider(slider, (grabber / 2f + ratio * (width - grabber)) / width, what);
    }

    /// <summary>Clicks a horizontal slider at <paramref name="fraction"/> of its width.</summary>
    public bool ClickSlider(Godot.Range? slider, double fraction, string what)
    {
        if (slider is null || !slider.IsVisibleInTree())
        {
            _log.Add("cannot click " + what + ": not shown");
            return false;
        }

        if (!ScrollIntoView(slider))
        {
            return false;
        }

        Vector2 point = new((float)(slider.Size.X * Math.Clamp(fraction, 0, 1)), slider.Size.Y * 0.5f);
        return ClickAt(slider.GetGlobalTransformWithCanvas() * point, what, slider.GetViewport());
    }

    /// <summary>Clicks a row of a tree (the server browser's list).</summary>
    public bool ClickTreeItem(Tree tree, TreeItem item, string what)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(item);
        tree.ScrollToItem(item);
        Rect2 area = tree.GetItemAreaRect(item);
        Vector2 at = area.Position + new Vector2(Math.Min(area.Size.X * 0.5f, 120f), area.Size.Y * 0.5f) -
            new Vector2(0f, tree.GetScroll().Y);
        return ClickAt(tree.GetGlobalTransformWithCanvas() * at, what, tree.GetViewport());
    }

    /// <summary>Clicks an edit box, selects its content and types <paramref name="text"/> as key presses.</summary>
    public bool Type(LineEdit? edit, string text, string what)
    {
        if (edit is null || !edit.IsVisibleInTree())
        {
            _log.Add("cannot type into " + what + ": not shown");
            return false;
        }

        if (!ScrollIntoView(edit))
        {
            return false;
        }

        Viewport viewport = edit.GetViewport();
        if (!ClickAt(edit.GetGlobalTransformWithCanvas() * (edit.Size * 0.5f), what, viewport)) return false;
        Key(Godot.Key.A, ctrl: true, viewport: viewport);
        Key(Godot.Key.Backspace, viewport: viewport);
        foreach (char c in text)
        {
            var down = new InputEventKey { Pressed = true, Unicode = c, Keycode = KeyFor(c), PhysicalKeycode = KeyFor(c) };
            SendInput(viewport, down);
            SendInput(viewport, new InputEventKey { Pressed = false, Unicode = c, Keycode = KeyFor(c), PhysicalKeycode = KeyFor(c) });
        }

        _log.Add(string.Create(CultureInfo.InvariantCulture, $"type '{text}' into {what}"));
        _wait = SettleFrames;
        return true;
    }

    /// <summary>Presses and releases a key (Enter to submit, Escape...).</summary>
    public void Key(Key key, bool ctrl = false, Viewport? viewport = null)
    {
        SendInput(viewport ?? _tree.Root, new InputEventKey { Pressed = true, Keycode = key, PhysicalKeycode = key, CtrlPressed = ctrl });
        SendInput(viewport ?? _tree.Root, new InputEventKey { Pressed = false, Keycode = key, PhysicalKeycode = key, CtrlPressed = ctrl });
        _wait = SettleFrames;
    }

    /// <summary>Counts clicks that would have been outside the window, when a page is larger than it.</summary>
    public int OffScreen { get; private set; }

    private bool ClickAt(Vector2 at, string what, Viewport viewport)
    {
        if (!viewport.GetVisibleRect().HasPoint(at))
        {
            OffScreen++;
            _log.Add(string.Create(CultureInfo.InvariantCulture, $"{what} is off the window at ({at.X:0},{at.Y:0}): a player cannot click it"));
            _wait = SettleFrames;
            return false;
        }

        if (viewport != _tree.Root) viewport.NotifyMouseEntered();
        SendInput(viewport, new InputEventMouseMotion { Position = at, GlobalPosition = at });
        SendInput(viewport, new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at });
        SendInput(viewport, new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = at, GlobalPosition = at });
        Clicks++;
        _log.Add(string.Create(CultureInfo.InvariantCulture, $"click {what} at ({at.X:0},{at.Y:0})"));
        _wait = SettleFrames;
        return true;
    }

    private void SendInput(Viewport viewport, InputEvent input)
    {
        if (viewport == _tree.Root) Input.ParseInputEvent(input);
        else viewport.PushInput(input, inLocalCoords: true);
    }

    private static Key KeyFor(char c) => c switch
    {
        >= 'a' and <= 'z' => (Key)((int)Godot.Key.A + (c - 'a')),
        >= 'A' and <= 'Z' => (Key)((int)Godot.Key.A + (c - 'A')),
        >= '0' and <= '9' => (Key)((int)Godot.Key.Key0 + (c - '0')),
        '.' => Godot.Key.Period,
        ':' => Godot.Key.Colon,
        ' ' => Godot.Key.Space,
        '-' => Godot.Key.Minus,
        '_' => Godot.Key.Underscore,
        _ => Godot.Key.Unknown,
    };
}
