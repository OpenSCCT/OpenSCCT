using System.Linq;
using Godot;

namespace OpenScctGame.UI;

/// <summary>
/// A framed page over the current one, as Customize bots and Bot profiles use it: the page behind is dimmed and takes no
/// focus, Escape (the controller's B) closes, and the focus goes back where it was.
/// </summary>
public abstract partial class BotDialog : Control
{
    private readonly string _title;
    private bool _returned;

    protected BotDialog(string name, string title)
    {
        Name = name;
        _title = title;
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

    protected static void Tell(Label? status, string? text)
    {
        if (status is null) return;
        status.Text = text ?? string.Empty;
        status.Visible = status.Text.Length > 0;
    }
}
