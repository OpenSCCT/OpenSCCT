using System;
using Godot;

namespace OpenScctGame.UI;

/// <summary>
/// The "In the light" clothes for ordinary controls (docs/MENUS.md). Options keeps its lists, sliders and boxes with
/// everything they do and only changes how they are drawn.
/// </summary>
internal static class LightSkin
{
    /// <summary>On a list that Left and Right step through: the controller must not leave the column there.</summary>
    public const string StepsMeta = "light_steps";

    private const int WordSize = 17, CompactWordSize = 15;
    private const string Middle = "#7d9297";

    private static readonly Theme?[] Themes = new Theme?[4];

    /// <summary>The theme of a page, or of what lies on the lit row.</summary>
    public static Theme Theme(bool compact, bool lit = false) => Themes[(compact ? 1 : 0) + (lit ? 2 : 0)] ??= Build(compact ? CompactWordSize : WordSize, lit);

    private static Theme Build(int size, bool lit)
    {
        var theme = (Theme)UiStyle.MenuTheme.Duplicate();
        Color word = lit ? UiLight.Ink : UiLight.Text, part = lit ? UiLight.Ink : UiLight.Note;
        theme.DefaultFontSize = size;
        if (UiLight.Semi is { } semi) theme.DefaultFont = semi;
        if (UiLight.Regular is { } regular) theme.SetFont("font", "Label", regular);
        theme.SetColor("font_color", "Label", word);

        foreach (string type in new[] { "Button", "OptionButton", "MenuButton" })
        {
            foreach (string state in new[] { "normal", "disabled" }) theme.SetStylebox(state, type, UiLight.Fill(UiLight.Line, 10f, 4f));
            foreach (string state in new[] { "hover", "pressed", "hover_pressed", "focus" }) theme.SetStylebox(state, type, UiLight.Fill(UiLight.Paper, 10f, 4f));
            Words(theme, type, UiLight.Text, UiLight.Ink);
        }

        theme.SetIcon("arrow", "OptionButton", UiArt.Svg(14, 10, "<path d=\"M1.5 2L7 7.5L12.5 2\" fill=\"none\" stroke=\"#ffffff\" stroke-width=\"2\"/>"));
        theme.SetConstant("modulate_arrow", "OptionButton", 1);

        foreach (string type in new[] { "CheckBox", "CheckButton" })
        {
            foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" }) theme.SetStylebox(state, type, new StyleBoxEmpty { ContentMarginLeft = 2f, ContentMarginRight = 2f });
            Words(theme, type, word, word);
            theme.SetIcon("checked", type, Box(word, on: true));
            theme.SetIcon("unchecked", type, Box(word, on: false));
            theme.SetIcon("checked_disabled", type, Box(part with { A = 0.5f }, on: true));
            theme.SetIcon("unchecked_disabled", type, Box(part with { A = 0.5f }, on: false));
        }

        foreach (string type in new[] { "LineEdit", "TextEdit" })
        {
            theme.SetStylebox("normal", type, lit ? Outline(UiLight.Ink) : UiLight.Fill(UiLight.Ink, 8f, 3f));
            theme.SetStylebox("read_only", type, lit ? Outline(UiLight.Ink with { A = 0.4f }) : UiLight.Fill(UiLight.Ink with { A = 0.4f }, 8f, 3f));
            theme.SetStylebox("focus", type, UiLight.Fill(UiLight.Ink, 8f, 3f));
            theme.SetColor("font_color", type, word);
            theme.SetColor("font_uneditable_color", type, word);
            theme.SetColor("font_selected_color", type, UiLight.Ink);
            theme.SetColor("selection_color", type, UiLight.Note);
            theme.SetColor("caret_color", type, UiLight.Text);
            theme.SetColor("font_placeholder_color", type, word with { A = 0.65f });
            foreach (string colour in new[] { "clear_button_color", "clear_button_color_pressed" }) theme.SetColor(colour, type, UiLight.Note);
        }

        foreach (string side in new[] { "up", "down" })
        {
            foreach (string state in new[] { "", "_hovered", "_pressed", "_disabled" }) theme.SetStylebox(side + "_background" + state, "SpinBox", new StyleBoxEmpty());
            foreach (string state in new[] { "", "_hover", "_pressed" }) theme.SetColor(side + state + "_icon_modulate", "SpinBox", part);
            theme.SetColor(side + "_disabled_icon_modulate", "SpinBox", part with { A = 0.4f });
        }

        foreach (string type in new[] { "HSlider", "VSlider" })
        {
            theme.SetStylebox("slider", type, UiLight.Fill(lit ? UiLight.Ink with { A = 0.3f } : UiLight.Ink, 0f, 3f));
            foreach (string area in new[] { "grabber_area", "grabber_area_highlight" }) theme.SetStylebox(area, type, UiLight.Fill(lit ? UiLight.Ink : UiLight.Dim, 0f, 3f));
            foreach (string state in new[] { "grabber", "grabber_highlight", "grabber_disabled" })
                theme.SetIcon(state, type, UiArt.Svg(12, 22, $"<rect x=\"0\" y=\"0\" width=\"12\" height=\"22\" fill=\"{Hex(word)}\"/>"));
        }

        theme.SetStylebox("background", "ProgressBar", UiLight.Fill(lit ? UiLight.Ink with { A = 0.3f } : UiLight.Ink));
        theme.SetStylebox("fill", "ProgressBar", UiLight.Fill(part));
        foreach (string type in new[] { "VScrollBar", "HScrollBar" })
        {
            theme.SetStylebox("scroll", type, UiLight.Fill(UiLight.Ink, 4f, 4f));
            foreach (string state in new[] { "grabber", "grabber_highlight", "grabber_pressed" }) theme.SetStylebox(state, type, UiLight.Fill(state == "grabber" ? UiLight.Line : UiLight.Note, 4f, 4f));
        }

        theme.SetStylebox("panel", "TabContainer", new StyleBoxEmpty());
        theme.SetStylebox("panel", "PanelContainer", new StyleBoxEmpty());
        theme.SetStylebox("panel", "PopupPanel", Framed(8f));
        theme.SetStylebox("panel", "PopupMenu", Framed(4f));
        theme.SetStylebox("hover", "PopupMenu", UiLight.Fill(UiLight.Paper));
        theme.SetColor("font_color", "PopupMenu", UiLight.Text);
        theme.SetColor("font_hover_color", "PopupMenu", UiLight.Ink);
        theme.SetColor("font_separator_color", "PopupMenu", UiLight.Dim);
        theme.SetColor("font_disabled_color", "PopupMenu", UiLight.Dim with { A = 0.6f });
        foreach (string kind in new[] { "", "radio_" })
        {
            theme.SetIcon(kind + "checked", "PopupMenu", UiArt.Svg(16, 16, $"<rect x=\"3\" y=\"3\" width=\"10\" height=\"10\" fill=\"{Middle}\"/>"));
            theme.SetIcon(kind + "unchecked", "PopupMenu", UiArt.Svg(16, 16, $"<rect x=\"3\" y=\"3\" width=\"10\" height=\"10\" fill=\"none\" stroke=\"{Middle}\"/>"));
        }

        theme.SetStylebox("panel", "TooltipPanel", Framed(8f));
        theme.SetColor("font_color", "TooltipLabel", UiLight.Text);
        foreach (string type in new[] { "HSeparator", "VSeparator" })
            theme.SetStylebox("separator", type, new StyleBoxLine { Color = UiLight.Line, Thickness = 1, Vertical = type[0] == 'V' });
        return theme;
    }

    private static void Words(Theme theme, string type, Color rest, Color use)
    {
        theme.SetColor("font_color", type, rest);
        foreach (string state in new[] { "font_hover_color", "font_focus_color", "font_pressed_color", "font_hover_pressed_color" }) theme.SetColor(state, type, use);
        theme.SetColor("font_disabled_color", type, rest with { A = 0.45f });
    }

    private static string Hex(Color colour) => "#" + colour.ToHtml(false);

    private static Texture2D? Box(Color colour, bool on) => UiArt.Svg(20, 20,
        $"<rect x=\"2\" y=\"2\" width=\"16\" height=\"16\" fill=\"none\" stroke=\"{Hex(colour)}\" stroke-opacity=\"{(colour.A < 1f ? "0.5" : "1")}\" stroke-width=\"2\"/>" +
        (on ? $"<rect x=\"6\" y=\"6\" width=\"8\" height=\"8\" fill=\"{Hex(colour)}\"/>" : string.Empty));

    private static StyleBoxFlat Outline(Color colour)
    {
        StyleBoxFlat box = UiLight.Fill(Colors.Transparent, 8f, 3f);
        box.BorderColor = colour;
        box.SetBorderWidthAll(1);
        return box;
    }

    /// <summary>The frame of what lies over a page: lists, menus and tooltips.</summary>
    public static StyleBoxFlat Framed(float margin)
    {
        StyleBoxFlat box = UiLight.Fill(UiLight.Slate, margin, margin);
        box.BorderColor = UiLight.Line;
        box.SetBorderWidthAll(1);
        return box;
    }

    /// <summary>A list, menu or plain button that is an item of its own: lit while it has the focus, which the mouse moves.</summary>
    public static void Item(Button button, Color rest, float padding = 10f)
    {
        button.Flat = false;
        button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        void Relight()
        {
            bool lit = button.HasFocus();
            StyleBoxFlat box = UiLight.Fill(lit ? UiLight.Paper : rest, padding, 4f);
            StyleBoxFlat chosen = box;
            if (button.ToggleMode && !lit)
            {
                chosen = UiLight.Fill(UiLight.Line, padding, 4f);
                chosen.BorderColor = UiLight.Paper;
                chosen.BorderWidthLeft = 4;
            }

            Paint(button, box, chosen, lit ? UiLight.Ink : UiLight.Text);
        }

        button.FocusEntered += Relight;
        button.FocusExited += Relight;
        Relight();
        OnMoved(button, () =>
        {
            if (!button.HasFocus() && !button.Disabled) button.GrabFocus();
        });
        Popup(button);
    }

    /// <summary>A button on a row. On the lit row the one in use is dark and the others are outlined.</summary>
    public static void Part(Button button, bool lit)
    {
        StyleBoxFlat box = !lit || button.HasFocus() ? UiLight.Fill(UiLight.Ink, 10f, 4f) : Outline(UiLight.Ink);
        Paint(button, box, box, !lit || button.HasFocus() ? UiLight.Text : UiLight.Ink);
    }

    private static void Paint(Button button, StyleBox box, StyleBox chosen, Color words)
    {
        foreach (string state in new[] { "normal", "hover", "disabled" }) button.AddThemeStyleboxOverride(state, box);
        foreach (string state in new[] { "pressed", "hover_pressed" }) button.AddThemeStyleboxOverride(state, chosen);
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        foreach (string state in new[] { "font_color", "font_hover_color", "font_focus_color", "font_pressed_color", "font_hover_pressed_color" }) button.AddThemeColorOverride(state, words);
        button.AddThemeColorOverride("font_disabled_color", words with { A = 0.45f });
    }

    /// <summary>Real movement of the mouse over a control, without a button held.</summary>
    public static void OnMoved(Control control, Action moved) => control.GuiInput += input =>
    {
        if (input is InputEventMouseMotion { ButtonMask: 0, Relative: var by } && by != Vector2.Zero) moved();
    };

    /// <summary>Left and Right choose the entry before or after.</summary>
    public static void Steps(OptionButton list)
    {
        list.SetMeta(StepsMeta, true);
        list.GuiInput += input =>
        {
            if (input is not InputEventKey { Pressed: true, Keycode: Key.Left or Key.Right } key) return;
            list.AcceptEvent();
            int by = key.Keycode == Key.Left ? -1 : 1, at = list.Selected + by;
            while (at >= 0 && at < list.ItemCount && (list.IsItemDisabled(at) || list.IsItemSeparator(at))) at += by;
            if (at < 0 || at >= list.ItemCount) return;
            list.Select(at);
            list.EmitSignal(OptionButton.SignalName.ItemSelected, (long)at);
        };
    }

    /// <summary>A list opened from a page that is drawn larger is as large as the page.</summary>
    private static void Popup(Button button)
    {
        Window? popup = button switch { OptionButton o => o.GetPopup(), MenuButton m => m.GetPopup(), ColorPickerButton c => c.GetPopup(), _ => null };
        if (popup is null) return;
        popup.Theme = Theme(compact: false);
        void Fit()
        {
            float scale = Math.Max(1f, button.GetGlobalTransformWithCanvas().Scale.X);
            if (popup.ContentScaleFactor != scale) popup.ContentScaleFactor = scale;
        }

        // Before it opens: the list measures itself first.
        button.FocusEntered += Fit;
        button.ButtonDown += Fit;
    }

    /// <summary>The list or picker of a button on a row.</summary>
    public static void PartPopup(Button button) => Popup(button);

    /// <summary>Takes the colours off a label that a shared row builder gave it.</summary>
    public static void Words(Label label, Color colour, Font? font = null)
    {
        label.Modulate = Colors.White;
        label.AddThemeColorOverride("font_color", colour);
        if (font is not null) label.AddThemeFontOverride("font", font);
    }
}
