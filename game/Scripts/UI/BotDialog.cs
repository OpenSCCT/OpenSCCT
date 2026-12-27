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
    private readonly Vector2 _preferred;
    private readonly string _title;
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
        OpenLight();
    }

    /// <summary>What Escape and Cancel do: a page with unsaved changes asks first.</summary>
    protected virtual void RequestClose() => Close();

    /// <summary>Closes the page. The one behind takes the focus again at once, so it can open another in the same frame.</summary>
    protected void Close()
    {
        ReturnFocus();
        QueueFree();
    }

    public override void _ExitTree() => ReturnFocus();

    private void ReturnFocus()
    {
        if (_returned) return;
        _returned = true;
        Window?.Release();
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
