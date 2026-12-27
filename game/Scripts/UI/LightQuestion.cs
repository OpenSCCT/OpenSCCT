using System;
using System.Collections.Generic;
using Godot;

namespace OpenScctGame.UI;

/// <summary>A question with more than two answers in the "In the light" look. The first answer is the safe one: it is lit and Escape gives it.</summary>
public partial class LightQuestion : Control
{
    private Control? _focus;
    private readonly string _title, _text;
    private readonly (string Name, string Caption, Action Chosen)[] _answers;

    public LightQuestion() : this("LightQuestion", string.Empty, string.Empty) { }

    public LightQuestion(string name, string title, string text, params (string Name, string Caption, Action Chosen)[] answers)
    {
        Name = name;
        _title = title;
        _text = text;
        _answers = answers;
        MouseFilter = MouseFilterEnum.Stop;
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var dim = new ColorRect { Name = "Dim", Color = UiLight.Ink with { A = 0.78f }, MouseFilter = MouseFilterEnum.Ignore };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        var centre = new CenterContainer { Name = "Centre", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(centre);
        var panel = new PanelContainer { Name = "Box" };
        panel.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate, 32f, 28f));
        centre.AddChild(panel);
        var column = new VBoxContainer { Name = "Column", CustomMinimumSize = new Vector2(560f, 0f) };
        column.AddThemeConstantOverride("separation", 16);
        panel.AddChild(column);
        column.AddChild(UiLight.Label("Title", _title, 23, UiLight.Text, UiLight.Semi));
        Label text = UiLight.Label("Text", _text, 18, UiLight.Note);
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(text);
        var line = new HBoxContainer { Name = "Buttons" };
        line.AddThemeConstantOverride("separation", 10);
        column.AddChild(line);
        var buttons = new List<LightButton>();
        foreach ((string name, string caption, Action chosen) in _answers)
        {
            var button = new LightButton(name, chosen, UiLight.Line) { Text = caption, Padding = 12f, CustomMinimumSize = new Vector2(0f, 50f), SizeFlagsHorizontal = SizeFlags.ExpandFill };
            button.AddThemeFontSizeOverride("font_size", 19);
            button.Relight();
            line.AddChild(button);
            buttons.Add(button);
        }

        for (int i = 0; i < buttons.Count; i++)
        {
            LightButton button = buttons[i], before = buttons[Math.Max(0, i - 1)], after = buttons[Math.Min(buttons.Count - 1, i + 1)];
            button.FocusNeighborTop = button.FocusNeighborBottom = button.GetPathTo(button);
            button.FocusNeighborLeft = button.GetPathTo(before);
            button.FocusNeighborRight = button.GetPathTo(after);
            button.FocusNext = button.GetPathTo(buttons[(i + 1) % buttons.Count]);
            button.FocusPrevious = button.GetPathTo(buttons[(i + buttons.Count - 1) % buttons.Count]);
        }

        KeepSize(this, centre);
        if (buttons.Count == 0) return;
        _focus = buttons[0];
        _focus.GrabFocus();
    }

    /// <summary>The page under the question may ask for the focus while it is built again.</summary>
    public override void _Process(double delta)
    {
        if (_focus is null || IsQueuedForDeletion()) return;
        if (GetViewport().GuiGetFocusOwner() is { } focus && IsAncestorOf(focus)) _focus = focus;
        else _focus.GrabFocus();
    }

    public override void _Input(InputEvent @event)
    {
        if (_answers.Length == 0 || IsQueuedForDeletion() || @event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        GetViewport().SetInputAsHandled();
        _answers[0].Chosen();
    }

    /// <summary>Keeps a centred box as large as the pages under it on a big screen.</summary>
    internal static void KeepSize(Control over, Control centre)
    {
        centre.SetAnchorsAndOffsetsPreset(LayoutPreset.TopLeft);
        over.Resized += Fit;
        // Words that wrap are measured very tall before they have their width.
        centre.MinimumSizeChanged += () => Callable.From(Fit).CallDeferred();
        Fit();

        void Fit()
        {
            if (!IsInstanceValid(over) || !IsInstanceValid(centre)) return;
            float scale = Math.Max(1f, Math.Min(over.Size.X / 1280f, over.Size.Y / 720f));
            if (centre.Scale.X != scale)
            {
                centre.Scale = new Vector2(scale, scale);
                centre.OversamplingWithScale = OversamplingWithScaleEnum.Disabled;
                centre.OversamplingWithScale = OversamplingWithScaleEnum.Enabled;
                MenuPage.RedrawSoon(centre);
            }

            centre.Size = over.Size / scale;
        }
    }
}
