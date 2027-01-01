using System;
using Godot;

namespace OpenScctGame.UI;

/// <summary>
/// The art behind <see cref="UiStyle"/>, all our own and drawn at the window's size to stay sharp. The fonts are under
/// the SIL Open Font License (game/branding/fonts: Inter and JetBrains Mono).
/// </summary>
public static class UiArt
{
    // ---- palette --------------------------------------------------------------------------------------------------
    public static readonly Color Accent = new(0.49f, 1f, 0.58f, 1f);
    public static readonly Color Text = new(0.84f, 0.91f, 0.86f, 1f);
    public static readonly Color TextDim = new(0.52f, 0.62f, 0.55f, 1f);
    public static readonly Color Ink = new(0.015f, 0.024f, 0.02f, 1f);

    /// <summary>The menu page text (buttons, lists, labels).</summary>
    public static readonly Color MenuText = new(0.76f, 0.86f, 0.79f, 1f);

    /// <summary>Focused and highlighted text.</summary>
    public static readonly Color MenuFocus = new(0.68f, 1f, 0.74f, 1f);

    public static readonly Color MenuTitle = new(0.8f, 1f, 0.84f, 1f);

    public const int BodySize = 17;

    private const string InterPath = "res://branding/fonts/inter/InterVariable.ttf";
    private const string MonoPath = "res://branding/fonts/jetbrains-mono/JetBrainsMono-Medium.ttf";

    private static bool _fontsLoaded;
    private static Font? _body, _title, _caption;

    // ---- fonts ----------------------------------------------------------------------------------------------------

    /// <summary>Inter at weight 500, or null when the font file is missing.</summary>
    public static Font? BodyFont { get { LoadFonts(); return _body; } }

    /// <summary>Inter at weight 640, spaced out, for page titles.</summary>
    public static Font? TitleFont { get { LoadFonts(); return _title; } }

    /// <summary>JetBrains Mono, spaced out, for panel captions and small labels.</summary>
    public static Font? CaptionFont { get { LoadFonts(); return _caption; } }

    private static void LoadFonts()
    {
        if (_fontsLoaded)
        {
            return;
        }

        _fontsLoaded = true;
        FontFile? inter = LoadFont(InterPath);
        FontFile? mono = LoadFont(MonoPath);
        if (inter is not null)
        {
            _body = Weighted(inter, 500, 0);
            _title = Weighted(inter, 640, 4);
        }

        if (mono is not null)
        {
            _caption = new FontVariation { BaseFont = mono, SpacingGlyph = 2 };
        }

        _caption ??= _body;
    }

    private static FontVariation Weighted(Font font, int weight, int spacing) => new()
    {
        BaseFont = font,
        VariationOpentype = new Godot.Collections.Dictionary { { "wght", weight } },
        SpacingGlyph = spacing,
    };

    /// <summary>The imported font, or the raw file in a checkout whose fonts are not imported yet.</summary>
    internal static FontFile? LoadFont(string path)
    {
        FontFile? font = null;
        if (ResourceLoader.Exists(path))
        {
            font = ResourceLoader.Load<FontFile>(path);
        }

        if (font is null)
        {
            string file = ProjectSettings.GlobalizePath(path);
            if (System.IO.File.Exists(file))
            {
                var raw = new FontFile();
                if (raw.LoadDynamicFont(file) == Error.Ok)
                {
                    font = raw;
                }
            }
        }

        if (font is not null)
        {
            font.Antialiasing = TextServer.FontAntialiasing.Gray;
            font.Hinting = TextServer.Hinting.Light;
            font.SubpixelPositioning = TextServer.SubpixelPositioning.Auto;
            font.GenerateMipmaps = false;
        }

        return font;
    }

    // ---- boxes ----------------------------------------------------------------------------------------------------

    private static UiBox NewBox(float notch, float hMargin, float vMargin) => new()
    {
        Notch = notch,
        ContentMarginLeft = hMargin, ContentMarginRight = hMargin, ContentMarginTop = vMargin, ContentMarginBottom = vMargin,
    };

    /// <summary>The framed panel: dark glass, a faint border, bright corner ticks and faint scanlines.</summary>
    public static StyleBox PanelBox()
    {
        UiBox box = NewBox(12f, 14f, 10f);
        box.Fill = new Color(0.02f, 0.035f, 0.028f, 0.82f);
        box.Border = Accent with { A = 0.22f };
        box.Ticks = Accent with { A = 0.75f };
        box.TickLength = 16f;
        box.Scan = Accent with { A = 0.018f };
        return box;
    }

    public static StyleBox ButtonBox(string state)
    {
        UiBox box = NewBox(7f, 16f, 6f);
        switch (state)
        {
            case "hover":
                box.Fill = new Color(0.07f, 0.16f, 0.1f, 0.88f);
                box.Border = Accent with { A = 0.6f };
                box.Ticks = Accent;
                box.Bar = Accent with { A = 0.9f };
                break;
            case "pressed":
                box.Fill = new Color(0.12f, 0.3f, 0.17f, 0.92f);
                box.Border = Accent with { A = 0.85f };
                box.Ticks = Accent;
                box.Bar = Accent;
                box.Scan = Accent with { A = 0.05f };
                break;
            case "disabled":
                box.Fill = new Color(0.02f, 0.03f, 0.025f, 0.55f);
                box.Border = Accent with { A = 0.08f };
                break;
            case "focus":
                box.Expand = 3f;
                box.Border = Accent with { A = 0.7f };
                box.Ticks = Accent;
                box.TickLength = 6f;
                break;
            default:
                box.Fill = new Color(0.025f, 0.05f, 0.035f, 0.8f);
                box.Border = Accent with { A = 0.26f };
                box.Ticks = Accent with { A = 0.55f };
                break;
        }

        return box;
    }

    /// <summary>A map tile's state, like a button's. The selected (pressed) tile is clearly marked.</summary>
    public static StyleBox TileBox(string state)
    {
        UiBox box = NewBox(10f, 6f, 6f);
        box.TickLength = 14f;
        switch (state)
        {
            case "hover":
                box.Fill = new Color(0.05f, 0.11f, 0.07f, 0.9f);
                box.Border = Accent with { A = 0.5f };
                box.Ticks = Accent;
                break;
            case "pressed":
                box.Fill = new Color(0.08f, 0.2f, 0.11f, 0.94f);
                box.Border = Accent;
                box.BorderWidth = 2f;
                box.Ticks = Accent;
                box.TickWidth = 3f;
                box.TickLength = 20f;
                break;
            case "disabled":
                box.Fill = new Color(0.02f, 0.03f, 0.025f, 0.5f);
                box.Border = Accent with { A = 0.08f };
                break;
            case "focus":
                box.Expand = 3f;
                box.Border = Accent with { A = 0.6f };
                break;
            default:
                box.Fill = new Color(0.02f, 0.04f, 0.03f, 0.82f);
                box.Border = Accent with { A = 0.18f };
                box.Ticks = Accent with { A = 0.4f };
                break;
        }

        return box;
    }

    /// <summary>Edit boxes and lists.</summary>
    public static StyleBox FieldBox(bool focused)
    {
        UiBox box = NewBox(0f, 10f, 5f);
        box.Fill = new Color(0.008f, 0.016f, 0.012f, 0.85f);
        box.Border = focused ? Accent with { A = 0.75f } : Accent with { A = 0.2f };
        if (focused)
        {
            box.Ticks = Accent;
            box.TickLength = 6f;
        }

        return box;
    }

    private static StyleBoxFlat Flat(Color fill, float margin = 0f, Color? border = null, int borderWidth = 0) => new()
    {
        BgColor = fill, BorderColor = border ?? Colors.Transparent,
        BorderWidthLeft = borderWidth, BorderWidthRight = borderWidth, BorderWidthTop = borderWidth, BorderWidthBottom = borderWidth,
        ContentMarginLeft = margin, ContentMarginRight = margin, ContentMarginTop = margin, ContentMarginBottom = margin,
        AntiAliasing = false,
    };

    private static StyleBoxEmpty Empty(float h, float v) => new()
    {
        ContentMarginLeft = h, ContentMarginRight = h, ContentMarginTop = v, ContentMarginBottom = v,
    };

    // ---- icons ----------------------------------------------------------------------------------------------------

    private static string Hex(Color c) => "#" + c.ToHtml(false);

    /// <summary>An icon from SVG, sharp at any size. An image texture where DpiTexture is not available.</summary>
    internal static Texture2D? Svg(int w, int h, string body)
    {
        string svg = $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{w}\" height=\"{h}\" viewBox=\"0 0 {w} {h}\">{body}</svg>";
        try
        {
            if (DpiTexture.CreateFromString(svg, 1f, 1f, new Godot.Collections.Dictionary()) is { } dpi)
            {
                return dpi;
            }
        }
        catch (Exception)
        {
            // fall through to a plain image
        }

        var image = new Image();
        return image.LoadSvgFromString(svg, 2f) == Error.Ok ? ImageTexture.CreateFromImage(Resized(image, w, h)) : null;
    }

    private static Image Resized(Image image, int w, int h)
    {
        image.Resize(w, h, Image.Interpolation.Lanczos);
        return image;
    }

    private static Texture2D? CheckIcon(bool on, bool disabled)
    {
        string line = Hex(disabled ? TextDim : Accent);
        string op = disabled ? "0.35" : "0.85";
        string fill = on ? $"<rect x=\"6\" y=\"6\" width=\"8\" height=\"8\" fill=\"{line}\" opacity=\"{(disabled ? "0.4" : "1")}\"/>" : string.Empty;
        return Svg(20, 20, $"<path d=\"M4.5 1.5H18.5V15.5L15.5 18.5H1.5V4.5Z\" fill=\"#08100b\" fill-opacity=\"0.9\" stroke=\"{line}\" stroke-opacity=\"{op}\" stroke-width=\"1.2\"/>{fill}");
    }

    private static Texture2D? RadioIcon(bool on, bool disabled)
    {
        string line = Hex(disabled ? TextDim : Accent);
        string dot = on ? $"<path d=\"M10 5.5L14.5 10L10 14.5L5.5 10Z\" fill=\"{line}\"/>" : string.Empty;
        return Svg(20, 20, $"<path d=\"M10 1.8L18.2 10L10 18.2L1.8 10Z\" fill=\"#08100b\" fill-opacity=\"0.9\" stroke=\"{line}\" stroke-opacity=\"0.85\" stroke-width=\"1.2\"/>{dot}");
    }

    private static Texture2D? ToggleIcon(bool on, bool disabled)
    {
        string line = Hex(disabled ? TextDim : Accent);
        string knob = on
            ? $"<rect x=\"21\" y=\"4\" width=\"12\" height=\"12\" fill=\"{line}\"/>"
            : $"<rect x=\"5\" y=\"4\" width=\"12\" height=\"12\" fill=\"{Hex(TextDim)}\"/>";
        string track = on ? $"fill=\"{line}\" fill-opacity=\"0.2\"" : "fill=\"#08100b\"";
        return Svg(38, 20, $"<rect x=\"1.5\" y=\"1.5\" width=\"35\" height=\"17\" {track} stroke=\"{line}\" stroke-opacity=\"0.8\" stroke-width=\"1.2\"/>{knob}");
    }

    private static Texture2D? GrabberIcon(Color colour) =>
        Svg(14, 24, $"<path d=\"M2 1H12V19L7 23L2 19Z\" fill=\"#0b1a10\" stroke=\"{Hex(colour)}\" stroke-width=\"1.4\"/><rect x=\"6\" y=\"6\" width=\"2\" height=\"10\" fill=\"{Hex(colour)}\"/>");

    private static Texture2D? ArrowIcon() =>
        Svg(14, 10, $"<path d=\"M1.5 2L7 7.5L12.5 2\" fill=\"none\" stroke=\"{Hex(Accent)}\" stroke-width=\"1.6\"/>");

    // ---- theme ----------------------------------------------------------------------------------------------------

    /// <summary>The modern theme: every control the menus use, in our art.</summary>
    public static Theme BuildTheme()
    {
        var theme = new Theme { DefaultFontSize = BodySize };
        if (BodyFont is { } body)
        {
            theme.DefaultFont = body;
        }

        StyleBox normal = ButtonBox("normal"), hover = ButtonBox("hover"), pressed = ButtonBox("pressed");
        StyleBox disabled = ButtonBox("disabled"), focus = ButtonBox("focus");
        foreach (string type in new[] { "Button", "OptionButton", "MenuButton" })
        {
            theme.SetStylebox("normal", type, normal);
            theme.SetStylebox("hover", type, hover);
            theme.SetStylebox("pressed", type, pressed);
            theme.SetStylebox("hover_pressed", type, pressed);
            theme.SetStylebox("disabled", type, disabled);
            theme.SetStylebox("focus", type, focus);
            TextColours(theme, type);
        }

        theme.SetIcon("arrow", "OptionButton", ArrowIcon());
        theme.SetConstant("arrow_margin", "OptionButton", 10);

        // The map picker's tiles.
        theme.SetTypeVariation(UiStyle.TileVariation, "Button");
        foreach (string state in new[] { "normal", "hover", "pressed", "disabled", "focus" })
        {
            theme.SetStylebox(state, UiStyle.TileVariation, TileBox(state));
        }

        theme.SetStylebox("hover_pressed", UiStyle.TileVariation, TileBox("pressed"));

        // Check boxes, radio items and toggles: no frame, a faint highlight under the pointer.
        StyleBox checkHover = Flat(Accent with { A = 0.06f }, 4f);
        foreach (string type in new[] { "CheckBox", "CheckButton" })
        {
            theme.SetStylebox("normal", type, Empty(4f, 4f));
            theme.SetStylebox("pressed", type, Empty(4f, 4f));
            theme.SetStylebox("disabled", type, Empty(4f, 4f));
            theme.SetStylebox("hover", type, checkHover);
            theme.SetStylebox("hover_pressed", type, checkHover);
            theme.SetStylebox("focus", type, FieldBox(focused: true) is UiBox f ? WithExpand(f, 1f, transparentFill: true) : Empty(0f, 0f));
            TextColours(theme, type);
            theme.SetConstant("h_separation", type, 10);
        }

        Texture2D? on = CheckIcon(true, false), off = CheckIcon(false, false);
        Texture2D? onDis = CheckIcon(true, true), offDis = CheckIcon(false, true);
        Texture2D? rOn = RadioIcon(true, false), rOff = RadioIcon(false, false);
        Texture2D? rOnDis = RadioIcon(true, true), rOffDis = RadioIcon(false, true);
        theme.SetIcon("checked", "CheckBox", on);
        theme.SetIcon("unchecked", "CheckBox", off);
        theme.SetIcon("checked_disabled", "CheckBox", onDis);
        theme.SetIcon("unchecked_disabled", "CheckBox", offDis);
        theme.SetIcon("radio_checked", "CheckBox", rOn);
        theme.SetIcon("radio_unchecked", "CheckBox", rOff);
        theme.SetIcon("radio_checked_disabled", "CheckBox", rOnDis);
        theme.SetIcon("radio_unchecked_disabled", "CheckBox", rOffDis);
        Texture2D? tOn = ToggleIcon(true, false), tOff = ToggleIcon(false, false);
        theme.SetIcon("checked", "CheckButton", tOn);
        theme.SetIcon("unchecked", "CheckButton", tOff);
        theme.SetIcon("checked_disabled", "CheckButton", ToggleIcon(true, true));
        theme.SetIcon("unchecked_disabled", "CheckButton", ToggleIcon(false, true));
        theme.SetIcon("checked_mirrored", "CheckButton", tOn);
        theme.SetIcon("unchecked_mirrored", "CheckButton", tOff);

        // Option lists.
        UiBox popup = (UiBox)PanelBox();
        popup.Notch = 0f;
        popup.ContentMarginLeft = popup.ContentMarginRight = 4f;
        popup.ContentMarginTop = popup.ContentMarginBottom = 4f;
        popup.Fill = new Color(0.015f, 0.03f, 0.02f, 0.97f);
        theme.SetStylebox("panel", "PopupMenu", popup);
        theme.SetStylebox("hover", "PopupMenu", Flat(Accent with { A = 0.16f }, 2f));
        theme.SetColor("font_color", "PopupMenu", UiArt.MenuText);
        theme.SetColor("font_hover_color", "PopupMenu", MenuFocus);
        theme.SetColor("font_disabled_color", "PopupMenu", MenuText with { A = 0.35f });
        theme.SetColor("font_accelerator_color", "PopupMenu", TextDim);
        theme.SetIcon("checked", "PopupMenu", on);
        theme.SetIcon("unchecked", "PopupMenu", off);
        theme.SetIcon("radio_checked", "PopupMenu", rOn);
        theme.SetIcon("radio_unchecked", "PopupMenu", rOff);
        theme.SetConstant("v_separation", "PopupMenu", 8);
        theme.SetConstant("h_separation", "PopupMenu", 10);

        // Sliders: a thin dark track, the filled part in the accent colour, a notched grabber.
        StyleBoxFlat track = Flat(new Color(0.02f, 0.04f, 0.03f, 0.95f), 0f, Accent with { A = 0.25f }, 1);
        track.ContentMarginTop = track.ContentMarginBottom = 3f;
        StyleBoxFlat area = Flat(Accent with { A = 0.55f });
        area.ContentMarginTop = area.ContentMarginBottom = 3f;
        StyleBoxFlat areaHi = Flat(Accent with { A = 0.8f });
        areaHi.ContentMarginTop = areaHi.ContentMarginBottom = 3f;
        foreach (string type in new[] { "HSlider", "VSlider" })
        {
            theme.SetStylebox("slider", type, track);
            theme.SetStylebox("grabber_area", type, area);
            theme.SetStylebox("grabber_area_highlight", type, areaHi);
            theme.SetIcon("grabber", type, GrabberIcon(Accent with { A = 0.85f }));
            theme.SetIcon("grabber_highlight", type, GrabberIcon(MenuFocus));
            theme.SetIcon("grabber_disabled", type, GrabberIcon(TextDim));
        }

        // Scroll bars: thin, square, green.
        foreach (string type in new[] { "VScrollBar", "HScrollBar" })
        {
            StyleBoxFlat scroll = Flat(new Color(0f, 0f, 0f, 0.35f), 0f);
            scroll.ContentMarginLeft = scroll.ContentMarginRight = scroll.ContentMarginTop = scroll.ContentMarginBottom = 3f;
            theme.SetStylebox("scroll", type, scroll);
            theme.SetStylebox("scroll_focus", type, scroll);
            theme.SetStylebox("grabber", type, Flat(Accent with { A = 0.35f }, 3f));
            theme.SetStylebox("grabber_highlight", type, Flat(Accent with { A = 0.6f }, 3f));
            theme.SetStylebox("grabber_pressed", type, Flat(Accent with { A = 0.85f }, 3f));
        }

        // Edit boxes and lists.
        StyleBox field = FieldBox(false), fieldFocus = FieldBox(true);
        StyleBox selected = Flat(Accent with { A = 0.2f }, 2f), selectedFocus = Flat(Accent with { A = 0.3f }, 2f);
        StyleBox hovered = Flat(Accent with { A = 0.08f }, 2f);
        foreach (string type in new[] { "LineEdit", "TextEdit", "Tree", "ItemList", "RichTextLabel" })
        {
            theme.SetStylebox("normal", type, field);
            theme.SetStylebox("read_only", type, field);
            theme.SetStylebox("panel", type, field);
            theme.SetStylebox("focus", type, fieldFocus);
            theme.SetStylebox("selected", type, selected);
            theme.SetStylebox("selected_focus", type, selectedFocus);
            theme.SetStylebox("hovered", type, hovered);
            theme.SetStylebox("cursor", type, Flat(Colors.Transparent, 0f, Accent with { A = 0.6f }, 1));
            theme.SetStylebox("cursor_unfocused", type, Flat(Colors.Transparent, 0f, Accent with { A = 0.25f }, 1));
            theme.SetColor("font_color", type, MenuText);
            theme.SetColor("default_color", type, MenuText);
            theme.SetColor("font_selected_color", type, MenuFocus);
            theme.SetColor("font_hovered_color", type, MenuFocus);
            theme.SetColor("font_placeholder_color", type, TextDim with { A = 0.7f });
            theme.SetColor("caret_color", type, Accent);
            theme.SetColor("selection_color", type, Accent with { A = 0.3f });
        }

        theme.SetColor("title_button_color", "Tree", MenuFocus);
        theme.SetStylebox("title_button_normal", "Tree", Flat(new Color(0.04f, 0.08f, 0.05f, 0.9f), 4f));
        theme.SetStylebox("title_button_hover", "Tree", Flat(new Color(0.07f, 0.14f, 0.09f, 0.9f), 4f));
        theme.SetStylebox("title_button_pressed", "Tree", Flat(new Color(0.1f, 0.2f, 0.12f, 0.9f), 4f));
        theme.SetColor("guide_color", "Tree", Accent with { A = 0.08f });

        // Tabs (the options pages).
        StyleBoxFlat tabOn = Flat(new Color(0.06f, 0.14f, 0.08f, 0.9f), 0f);
        tabOn.BorderColor = Accent;
        tabOn.BorderWidthBottom = 2;
        StyleBoxFlat tabOff = Flat(new Color(0.02f, 0.035f, 0.028f, 0.75f), 0f);
        tabOff.BorderColor = Accent with { A = 0.18f };
        tabOff.BorderWidthBottom = 1;
        StyleBoxFlat tabHover = Flat(new Color(0.04f, 0.09f, 0.06f, 0.85f), 0f);
        tabHover.BorderColor = Accent with { A = 0.55f };
        tabHover.BorderWidthBottom = 1;
        foreach (StyleBoxFlat t in new[] { tabOn, tabOff, tabHover })
        {
            t.BorderWidthRight = 1;
            t.ContentMarginLeft = t.ContentMarginRight = 16f;
            t.ContentMarginTop = t.ContentMarginBottom = 7f;
        }

        foreach (string type in new[] { "TabContainer", "TabBar" })
        {
            theme.SetStylebox("tab_selected", type, tabOn);
            theme.SetStylebox("tab_unselected", type, tabOff);
            theme.SetStylebox("tab_hovered", type, tabHover);
            theme.SetStylebox("tab_disabled", type, tabOff);
            theme.SetStylebox("tab_focus", type, ButtonBox("focus"));
            theme.SetColor("font_selected_color", type, MenuFocus);
            theme.SetColor("font_unselected_color", type, TextDim);
            theme.SetColor("font_hovered_color", type, MenuText);
            theme.SetColor("font_disabled_color", type, TextDim with { A = 0.4f });
        }

        theme.SetStylebox("panel", "TabContainer", PanelBox());
        theme.SetStylebox("tabbar_background", "TabContainer", Empty(0f, 0f));

        // Panels, separators, progress bars, tooltips.
        theme.SetStylebox("panel", "PanelContainer", PanelBox());
        StyleBoxLine hLine = new() { Color = Accent with { A = 0.2f }, Thickness = 1 };
        StyleBoxLine vLine = new() { Color = Accent with { A = 0.2f }, Thickness = 1, Vertical = true };
        theme.SetStylebox("separator", "HSeparator", hLine);
        theme.SetStylebox("separator", "VSeparator", vLine);
        theme.SetStylebox("background", "ProgressBar", Flat(new Color(0.02f, 0.04f, 0.03f, 0.95f), 0f, Accent with { A = 0.25f }, 1));
        theme.SetStylebox("fill", "ProgressBar", Flat(Accent with { A = 0.7f }, 0f));
        theme.SetColor("font_color", "ProgressBar", Text);
        theme.SetStylebox("panel", "TooltipPanel", LightSkin.Framed(8f));
        theme.SetColor("font_color", "TooltipLabel", UiLight.Text);

        theme.SetColor("font_color", "Label", Text);
        return theme;
    }

    private static StyleBox WithExpand(UiBox box, float expand, bool transparentFill)
    {
        box.Expand = expand;
        if (transparentFill)
        {
            box.Fill = Colors.Transparent;
        }

        return box;
    }

    private static void TextColours(Theme theme, string type)
    {
        theme.SetColor("font_color", type, MenuText);
        theme.SetColor("font_hover_color", type, MenuFocus);
        theme.SetColor("font_focus_color", type, MenuFocus);
        theme.SetColor("font_pressed_color", type, MenuFocus);
        theme.SetColor("font_hover_pressed_color", type, MenuFocus);
        theme.SetColor("font_disabled_color", type, MenuText with { A = 0.35f });
        theme.SetColor("icon_normal_color", type, Colors.White);
        theme.SetColor("icon_hover_color", type, Colors.White);
        theme.SetColor("icon_pressed_color", type, Colors.White);
        theme.SetColor("icon_focus_color", type, Colors.White);
    }
}
