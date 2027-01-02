using System;
using Godot;

namespace OpenScctGame.UI;

/// <summary>The frame of the "In the light" Career and Learn pages: bar, heading, keys and focus.</summary>
internal sealed class LightCareerFrame : LightMenuFrame
{
    /// <param name="enter">Gives the focus to the page's first choice.</param>
    public LightCareerFrame(MenuPage page, Control canvas, CareerPart part, Action<CareerPart> open, Action enter, params (string Keyboard, string Pad, string Text)[] keys)
        : this(page, canvas, LightTab.Career, "Career", new LightCareerHead(part, open), () => open(CareerPart.Overview), enter, keys) { }

    /// <param name="place">Comes before the name of the page's main part.</param>
    /// <param name="stay">What a press on the bar's current tab does.</param>
    public LightCareerFrame(MenuPage page, Control canvas, LightTab tab, string place, LightCareerHead head, Action stay, Action enter, (string Keyboard, string Pad, string Text)[] keys)
        : base(page, canvas, tab, stay, place + "Main", enter, keys)
    {
        Head = head;
        Main.AddChild(Head);
    }

    public LightCareerHead Head { get; }

    /// <summary>Fits the frame to the window. True when the page must fit its own parts too.</summary>
    public bool Fit(Vector2 layout)
    {
        PlayRowSize size = LightSheet.SizeOf(layout);
        FitWidth(size, layout);
        if (Size == size) return false;
        FitHeight(size);
        Head.Fit(size);
        return true;
    }

    /// <summary>Tab moves between groups.</summary>
    public void Input(InputEvent input)
    {
        if (!Pressed(input, out InputEventKey? key, out Control? focus) || key.Keycode != Key.Tab) return;
        UiLight.NextGroup(
        [
            (Head.Current, [Head]), .. Groups(), (Keys.BackButton, [Keys]), (Bar.Current, [Bar]),
        ], focus, key.ShiftPressed).GrabFocus();
        Page.GetViewport().SetInputAsHandled();
    }

    /// <summary>A row that shows whose progress this is and switches it when pressed.</summary>
    public static LightValueRow ProgressRow(Action changed)
    {
        LightValueRow? row = null;
        row = new LightValueRow("ProgressRow", () =>
        {
            ProgressSourceBar.Offline = !ProgressSourceBar.Offline;
            ShowProgress(row!);
            changed();
        }) { TooltipText = "Online is your account’s progress. Offline is kept on this PC. Select to see the other." };
        ShowProgress(row);
        return row;
    }

    private static void ShowProgress(LightValueRow row) => row.Set("Progress", ProgressSourceBar.Offline ? "Offline" : "Online");

    public static void FitButton(LightButton button, bool compact) =>
        button.Fit(compact ? 36f : 46f, compact ? 10f : 14f, compact ? 15 : 18);
}
