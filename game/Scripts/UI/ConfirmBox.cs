using System;
using Godot;

namespace OpenScctGame.UI;

/// <summary>A Yes/No question over the page (GUIYesNoPage). Escape answers No. Frees itself once answered.</summary>
public partial class ConfirmBox : Control
{
    private Label? _text;
    private bool _answered;

    public ConfirmBox()
    {
        Name = "ConfirmBox";
    }

    public string Question { get; init; } = string.Empty;

    public string YesCaption { get; init; } = "Yes";

    public string NoCaption { get; init; } = "No";

    public Action? Yes { get; init; }

    /// <summary>Runs on No and on Escape.</summary>
    public Action? No { get; init; }

    public Button? YesButton { get; private set; }

    public Button? NoButton { get; private set; }

    /// <summary>Opens the box, or returns null when one of that name is already open there.</summary>
    public static ConfirmBox? Open(Node parent, ConfirmBox box)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(box);
        if (parent.GetNodeOrNull(box.Name.ToString()) is not null)
        {
            box.QueueFree();
            return null;
        }

        parent.AddChild(box);
        return box;
    }

    /// <summary>Changes the question, for the countdown's seconds.</summary>
    public void SetQuestion(string text)
    {
        if (_text is not null)
        {
            _text.Text = text;
        }
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Theme = UiStyle.MenuTheme;
        BuildLight();
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            GetViewport().SetInputAsHandled();
            Answer(false);
        }
    }

    /// <summary>Answers as if a button was pressed. The countdown answers No when it ends.</summary>
    public void Answer(bool yes)
    {
        if (_answered)
        {
            return;
        }

        _answered = true;
        QueueFree();
        (yes ? Yes : No)?.Invoke();
    }
}
