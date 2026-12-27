using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace OpenScctGame.UI;

/// <summary>
/// A row of the "In the light" Options: a setting's name with the controls that change it. The whole row is lit while one of
/// them has the focus. A row that only tells something takes the focus itself, so that it can be reached and read.
/// </summary>
internal sealed class LightSetting
{
    private readonly Label _label;
    private readonly Control[] _parts;
    private readonly NotchedSlider[] _sliders;
    private readonly Label[] _words;
    private readonly bool _pressable;
    private bool _compact, _lit;

    /// <param name="panel">The row, which already holds the label and the controls.</param>
    /// <param name="pressable">A click beside the controls uses the first one.</param>
    public LightSetting(PanelContainer panel, Label label, bool pressable = true)
    {
        Panel = panel;
        _label = label;
        _pressable = pressable;
        Control[] all = [.. panel.FindChildren("*", nameof(Control), true, false).OfType<Control>()];
        _sliders = [.. all.OfType<NotchedSlider>()];
        _words = [.. all.OfType<Label>()];
        foreach (Label word in _words) word.Modulate = Colors.White;
        label.RemoveThemeColorOverride("font_color");
        if (UiLight.Semi is { } font) label.AddThemeFontOverride("font", font);
        _parts = [.. all.Select(c => c is SpinBox number ? number.GetLineEdit() : c).Where(c => c.FocusMode == Control.FocusModeEnum.All).Distinct()];
        if (_parts.Length == 0)
        {
            panel.FocusMode = Control.FocusModeEnum.All;
            _parts = [panel];
        }

        panel.MouseFilter = Control.MouseFilterEnum.Stop;
        foreach (Control part in _parts)
        {
            part.FocusEntered += Relight;
            part.FocusExited += Relight;
            // The words beside a control are not its own: a screen reader needs them on the control.
            if (part == Main || part is not Button { Text.Length: > 0 }) part.AccessibilityName = label.Text;
            if (part is Button button and not CheckBox)
            {
                button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
                LightSkin.PartPopup(button);
                LightSkin.OnMoved(button, () =>
                {
                    if (!button.HasFocus() && !button.Disabled) button.GrabFocus();
                });
            }
            else LightSkin.OnMoved(part, Light);
        }

        if (!_parts.Contains(panel)) LightSkin.OnMoved(panel, Light);
        panel.GuiInput += Clicked;
        Numbers(all);
        if (Main is OptionButton list) LightSkin.Steps(list);
        Relight();
    }

    /// <summary>Raised when the row gets the light.</summary>
    public event Action? Lit;

    public PanelContainer Panel { get; }

    /// <summary>What has the focus when the row is reached.</summary>
    public Control Main => _parts[0];

    public string Title => _label.Text;

    public bool IsLit => _lit;

    /// <summary>What a screen reader says after the name.</summary>
    public string Help { set => Main.AccessibilityDescription = value; }

    /// <summary>What Up and Down reach on this row, line by line. A number beside a slider is reached with Enter.</summary>
    public IEnumerable<Control[]> Lines()
    {
        var lines = new List<List<Control>>();
        foreach (Control part in _parts.Where(p => p.IsVisibleInTree() && p is not BaseButton { Disabled: true }))
        {
            if (part.GetParent() is SpinBox && _sliders.Length > 0) continue;
            float middle = part.GetGlobalRect().GetCenter().Y;
            if (lines.LastOrDefault() is { } line && Math.Abs(line[0].GetGlobalRect().GetCenter().Y - middle) < 6f) line.Add(part);
            else lines.Add([part]);
        }

        return lines.Select(l => l.ToArray());
    }

    public bool Holds(Control focus) => _parts.Contains(focus);

    public void Light()
    {
        if (!_lit) Main.GrabFocus();
    }

    /// <summary>A switch says On or Off beside its box.</summary>
    public void Sync()
    {
        if (Main is not CheckBox box) return;
        string text = box.ButtonPressed ? "On" : "Off";
        if (box.Text != text) box.Text = text;
    }

    public void Fit(bool compact)
    {
        _compact = compact;
        Relight();
    }

    private void Relight()
    {
        bool lit = _parts.Any(p => p.HasFocus());
        float side = _compact ? 10f : 14f;
        Panel.AddThemeStyleboxOverride("panel", UiLight.Fill(lit ? UiLight.Paper : UiLight.Slate, side, _compact ? 4f : 6f));
        Panel.Theme = LightSkin.Theme(_compact, lit);
        foreach (NotchedSlider slider in _sliders) slider.NotchColour = lit ? UiLight.Ink : UiLight.Dim;
        foreach (Control part in _parts)
        {
            if (part is Button button and not CheckBox) LightSkin.Part(button, lit);
            else if (part is LineEdit field) field.AddThemeColorOverride("font_color", !lit || field.HasFocus() ? UiLight.Text : UiLight.Ink);
        }

        bool came = lit && !_lit;
        _lit = lit;
        if (came) Lit?.Invoke();
    }

    private void Clicked(InputEvent input)
    {
        if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
        Panel.AcceptEvent();
        if (!Main.HasFocus()) Main.GrabFocus();
        if (!_pressable || Main is BaseButton { Disabled: true }) return;
        if (Main is CheckBox box) box.ButtonPressed = !box.ButtonPressed;
        else if (Main is OptionButton list) list.ShowPopup();
    }

    /// <summary>Enter on a slider goes to the number beside it, and Enter or Escape there goes back.</summary>
    private void Numbers(Control[] all)
    {
        if (_sliders.Length == 0 || all.OfType<SpinBox>().FirstOrDefault() is not { } number) return;
        LineEdit field = number.GetLineEdit();
        Slider slider = _sliders[0];
        slider.GuiInput += input =>
        {
            if (input is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter }) return;
            slider.AcceptEvent();
            field.GrabFocus();
            field.Edit();
            field.SelectAll();
        };
        field.TextSubmitted += _ => slider.CallDeferred(Control.MethodName.GrabFocus);
        field.GuiInput += input =>
        {
            if (input is not InputEventKey { Pressed: true, Keycode: Key.Escape }) return;
            field.AcceptEvent();
            field.Text = number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            slider.GrabFocus();
        };
    }
}

/// <summary>What the lit setting does, beside the settings or under them in a small window.</summary>
internal sealed partial class LightHelp : PanelContainer
{
    private readonly BoxContainer _line = new() { Name = "Line", Vertical = true };

    public LightHelp()
    {
        Name = "Help";
        _line.AddThemeConstantOverride("separation", 14);
        AddChild(_line);
        Title = UiLight.Label("SettingsDetailsTitle", string.Empty, 22, UiLight.Text, UiLight.Bold);
        Title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Text = UiLight.Label("SettingsDetailsText", string.Empty, 17, UiLight.Note);
        Text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Words = new VBoxContainer { Name = "Words", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        Words.AddChild(Title);
        Words.AddChild(Text);
        _line.AddChild(Words);
    }

    public Label Title { get; }

    public Label Text { get; }

    public VBoxContainer Words { get; }

    /// <summary>A picture that belongs to the settings, over the words.</summary>
    public Control? Picture
    {
        get;
        init
        {
            field = value;
            if (value is null) return;
            _line.AddChild(value);
            _line.MoveChild(value, 0);
        }
    }

    public void Show(string title, string text)
    {
        Title.Text = title;
        Text.Text = text;
    }

    public void Fit(PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact;
        AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate, compact ? 12f : size == PlayRowSize.Medium ? 18f : 26f, compact ? 8f : size == PlayRowSize.Medium ? 16f : 22f));
        // Under the settings it keeps its height, so that the list does not move from one setting to the next.
        CustomMinimumSize = compact ? new Vector2(0f, 122f) : new Vector2(size == PlayRowSize.Medium ? 290f : 380f, 0f);
        _line.Vertical = !compact;
        Words.AddThemeConstantOverride("separation", compact ? 0 : 10);
        if (Picture is not null) Picture.CustomMinimumSize = compact ? new Vector2(180f, 0f) : new Vector2(0f, size == PlayRowSize.Medium ? 170f : 230f);
        Title.AddThemeFontSizeOverride("font_size", compact ? 16 : size == PlayRowSize.Medium ? 21 : 26);
        foreach (Label words in Words.GetChildren().OfType<Label>().Skip(1))
        {
            words.AddThemeFontSizeOverride("font_size", compact ? 14 : size == PlayRowSize.Medium ? 16 : 19);
            words.AddThemeConstantOverride("line_spacing", compact ? -4 : -1);
        }
    }
}
