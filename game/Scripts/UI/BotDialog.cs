using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace OpenScctGame.UI;

/// <summary>
/// A framed page over the current one, as Customize bots and Bot profiles use it: the page behind is dimmed and takes no
/// focus, Escape (the controller's B) closes, and the focus goes back where it was.
/// </summary>
public abstract partial class BotDialog : Control
{
    private readonly Dictionary<Control, FocusModeEnum> _backgroundFocus = new();
    private readonly Vector2 _preferred;
    private readonly string _title;
    private Control? _previousFocus;
    private PanelContainer? _panel;
    private SceneTree? _tree;
    private bool _returned;

    protected BotDialog(string name, string title, Vector2 preferred)
    {
        Name = name;
        _title = title;
        _preferred = preferred;
    }

    /// <summary>Another page or a question is open over this one.</summary>
    protected bool Covered => GetChildren().Any(c => c is BotDialog or ConfirmBox && !c.IsQueuedForDeletion());

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Theme = UiStyle.MenuTheme;
        if (UiStyle.IsLight && !OperatingSystem.IsBrowser())
        {
            OpenLight();
            return;
        }

        _previousFocus = GetViewport().GuiGetFocusOwner();
        foreach (Node node in GetParent().FindChildren("*", nameof(Control), true, false)) KeepOut(node);
        _tree = GetTree();
        _tree.NodeAdded += KeepOut; // A lobby makes its rows anew while this page is open.
        var dim = new ColorRect { Name = "Dim", Color = new Color(0, 0, 0, 0.8f), MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        _panel = new PanelContainer { Name = "BotPanel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", UiStyle.MenuPanelBox());
        AddChild(_panel);
        var margin = new MarginContainer();
        foreach (string edge in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + edge, 12);
        _panel.AddChild(margin);
        var column = new VBoxContainer { Name = "Column" };
        column.AddThemeConstantOverride("separation", 10);
        margin.AddChild(column);
        var title = new Label { Name = "Title", Text = _title, Modulate = UiStyle.MenuFocus };
        title.AddThemeFontSizeOverride("font_size", 26);
        column.AddChild(title);
        Build(column);
        FitPanel();
    }

    /// <summary>Takes the focus from a control of the page behind until this one closes.</summary>
    private void KeepOut(Node node)
    {
        if (node is not Control { FocusMode: not FocusModeEnum.None } control || control == this || IsAncestorOf(control) || !GetParent().IsAncestorOf(control)) return;
        for (Node? above = control.GetParent(); above is not null && above != GetParent(); above = above.GetParent())
            if (above is ConfirmBox) return; // A question of the page behind is on top of this one.
        _backgroundFocus[control] = control.FocusMode;
        control.FocusMode = FocusModeEnum.None;
    }

    /// <summary>Fills the page under its title.</summary>
    protected abstract void Build(VBoxContainer column);

    /// <summary>Lays the page out for its width.</summary>
    protected virtual void Fit(float width)
    {
    }

    /// <summary>What Escape and Cancel do: a page with unsaved changes asks first.</summary>
    protected virtual void RequestClose() => Close();

    /// <summary>Closes the page. The one behind takes the focus again at once, so it can open another in the same frame.</summary>
    protected void Close()
    {
        ReturnFocus();
        QueueFree();
    }

    public override void _Process(double delta) => FitPanel();

    private void FitPanel()
    {
        if (_panel is null) return;
        LobbyPanels.FitDialog(_panel, Size, _preferred);
        Fit(_panel.Size.X);
    }

    public override void _ExitTree() => ReturnFocus();

    private void ReturnFocus()
    {
        if (_returned) return;
        _returned = true;
        if (Window is not null)
        {
            Window.Release();
            return;
        }

        _tree!.NodeAdded -= KeepOut;
        foreach (var entry in _backgroundFocus)
            if (IsInstanceValid(entry.Key)) entry.Key.FocusMode = entry.Value;
        if (IsInstanceValid(_previousFocus) && _previousFocus!.IsVisibleInTree()) _previousFocus.GrabFocus();
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        GetViewport().SetInputAsHandled();
        if (!StepBack()) RequestClose();
    }

    protected static ScrollContainer Scroll(Container parent)
    {
        var scroll = new ScrollContainer
        {
            Name = "Scroll", FollowFocus = true, SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        parent.AddChild(scroll);
        return scroll;
    }

    protected static HFlowContainer Buttons(Container parent, string name = "Buttons", bool end = true)
    {
        var buttons = new HFlowContainer { Name = name, Alignment = end ? FlowContainer.AlignmentMode.End : FlowContainer.AlignmentMode.Begin };
        buttons.AddThemeConstantOverride("h_separation", 10);
        parent.AddChild(buttons);
        return buttons;
    }

    protected static Button Action(Container parent, string text, System.Action action, string name, bool primary = false)
    {
        Button button = UiStyle.MenuButton(text, action, name);
        button.CustomMinimumSize = new Vector2(130, 40);
        if (primary) button.AddThemeColorOverride("font_color", UiStyle.MenuFocus);
        // Left and right go along the buttons. The nearest one by distance can pass over a button of a wrapped row.
        Button? before = parent.GetChildren().OfType<Button>().LastOrDefault();
        parent.AddChild(button);
        if (before is not null)
        {
            before.FocusNeighborRight = before.GetPathTo(button);
            button.FocusNeighborLeft = button.GetPathTo(before);
        }

        return button;
    }

    /// <summary>A line for what just happened, hidden while empty.</summary>
    protected static Label StatusLine(Container parent)
    {
        Label status = LobbyPanels.Text();
        status.Name = "Status";
        status.Modulate = UiStyle.MenuFocus;
        status.Visible = false;
        parent.AddChild(status);
        return status;
    }

    protected static void Tell(Label? status, string? text)
    {
        if (status is null) return;
        status.Text = text ?? string.Empty;
        status.Visible = status.Text.Length > 0;
    }
}
