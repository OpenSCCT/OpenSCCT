using System;
using Godot;
using OpenScctGame.Hud;
using OpenScctGame.Hud.Magma;

namespace OpenScctGame.UI;

/// <summary>Which art the menus draw.</summary>
public enum UiLook
{
    /// <summary>Our own art, drawn at the window's size (<see cref="UiArt"/>). The default.</summary>
    Modern,

    /// <summary>The original's GUI textures and the HUD's bitmap font (the converted UI content), as before.</summary>
    Original,

    /// <summary>
    /// "In the light" (<see cref="UiLight"/>): the item in use is lit and the rest stays in shadow. Only the main menu
    /// has this look so far; every other page draws the modern one.
    /// </summary>
    Light,
}

/// <summary>
/// The front end's look. <see cref="UiLook.Light"/> is the default. <see cref="UiLook.Modern"/> is our earlier art (<see cref="UiArt"/>);
/// <see cref="UiLook.Original"/> is the HUD's HandelGothic bitmap font turned into a Godot font and the original's PC
/// menu textures (when the UI content is converted). Pick the original with <c>SVM_UI_LOOK=original</c> or
/// <c>--svm-ui-look=original</c>. Both older looks are for tests until their code is gone: players have no setting for them.
/// </summary>
public static class UiStyle
{
    /// <summary>The theme type variation of the map picker's tiles.</summary>
    public const string TileVariation = "MapTile";

    public static readonly Color Panel = new(0f, 0f, 0f, 0.55f);

    private static UiLook? _look;
    private static bool _lookRead;
    private static Theme? _theme;
    private static HudAssets? _assets;
    private static bool _loaded;

    /// <summary>The look in use: the command line, then SVM_UI_LOOK, else <see cref="DefaultLook"/>. Setting it rebuilds the themes.</summary>
    public static UiLook Look
    {
        get
        {
            // Only a chosen look is kept: a smoke run says that it is one after the first page asked.
            if (!_lookRead) (_look, _lookRead) = (ReadLook(), true);
            return _look ?? DefaultLook;
        }
        set
        {
            (_look, _lookRead) = (value, true);
            _theme = null;
            _menuTheme = null;
        }
    }

    /// <summary>True when the pages that have the "In the light" look draw it.</summary>
    public static bool IsLight => Look == UiLook.Light;

    public static Color Background => UiArt.Ink;

    public static Color Text => UiArt.Text;

    public static Color Dim => UiArt.TextDim;

    /// <summary>Parses a look's name ("original", "modern", "light"), or null.</summary>
    public static UiLook? ParseLook(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "original" or "classic" => UiLook.Original,
        "modern" => UiLook.Modern,
        "light" => UiLook.Light,
        _ => null,
    };

    private static UiLook? ReadLook()
    {
        const string flag = "--svm-ui-look=";
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith(flag, StringComparison.OrdinalIgnoreCase) && ParseLook(arg[flag.Length..]) is { } fromArg)
            {
                return fromArg;
            }
        }

        if (ParseLook(System.Environment.GetEnvironmentVariable("SVM_UI_LOOK")) is { } fromEnv)
        {
            return fromEnv;
        }

        return null;
    }

    /// <summary>
    /// Light for players. Smoke runs keep the modern look unless
    /// they ask for another, because many of them check that look's pages.
    /// </summary>
    public static UiLook DefaultLook =>
        OpenScctGame.Options.SettingsStore.Isolated ? UiLook.Modern : UiLook.Light;

    /// <summary>The converted UI content, or null when it is not there.</summary>
    public static HudAssets? Assets
    {
        get
        {
            if (!_loaded)
            {
                _loaded = true;
                _assets = HudAssets.TryLoad(null, out _);
            }

            return _assets;
        }
    }

    public static Theme Theme => _theme ??= BuildTheme();

    /// <summary>Page text. Original: sSTY_PcButton / sSTY_PcList FontColors[0] (58, 73, 58), doubled.</summary>
    public static Color MenuText => UiArt.MenuText;

    /// <summary>Focused text. Original: the styles' focused FontColors[2] (93, 117, 92), doubled.</summary>
    public static Color MenuFocus => UiArt.MenuFocus;

    /// <summary>Page titles. Original: GUIPage.MyDrawPage's title colour (69, 85, 69), doubled.</summary>
    public static Color MenuTitle => UiArt.MenuTitle;

    /// <summary>Disabled text (the styles' disabled FontColors[4], alpha 64).</summary>
    public static Color MenuDisabled => MenuText with { A = 0.35f };

    private static Theme? _menuTheme;

    /// <summary>The front end's theme in the PC menus' look: the HUD font, the PC button and list boxes, the style colours.</summary>
    public static Theme MenuTheme => _menuTheme ??= BuildMenuTheme();

    /// <summary>
    /// A converted PC menu texture (the ui step's GUIContent and Menu_PC groups), or null. The modern look has none,
    /// except our own drawing of the ones a page shows as an icon (<see cref="UiArt.Icon"/>: the speaking icon).
    /// </summary>
    public static Texture2D? MenuTexture(string package, string name) => UiArt.Icon(name);

    private static StyleBox Box(string texture, Color fallbackFill, Color fallbackBorder)
    {
        if (MenuTexture("Menu_PC", texture) is { } t)
        {
            var box = new StyleBoxTexture { Texture = t, ContentMarginLeft = 10f, ContentMarginRight = 10f, ContentMarginTop = 4f, ContentMarginBottom = 4f };
            box.TextureMarginLeft = box.TextureMarginRight = box.TextureMarginTop = box.TextureMarginBottom = 4f;
            return box;
        }

        return new StyleBoxFlat
        {
            BgColor = fallbackFill, BorderColor = fallbackBorder, BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
            ContentMarginLeft = 10f, ContentMarginRight = 10f, ContentMarginTop = 4f, ContentMarginBottom = 4f,
        };
    }

    /// <summary>The framed panel of the pages (Menu_PC Saquare_BOX).</summary>
    public static StyleBox MenuPanelBox()
    {
        return UiArt.PanelBox();
    }

    /// <summary>The frame around a map picture.</summary>
    public static StyleBox ThumbBox()
    {
        return UiArt.ThumbBox();
    }

    private static Theme BuildMenuTheme()
    {
        var theme = (Theme)Theme.Duplicate();
        return theme;
    }

    /// <summary>
    /// The page background (GUIPage.Background: GUIContent "fond"), stretched to cover the window, over the plain dark
    /// colour that shows without converted content.
    /// </summary>
    public static Control MenuBackdrop()
    {
        var modern = new Control { Name = "Backdrop", AnchorRight = 1f, AnchorBottom = 1f, MouseFilter = Control.MouseFilterEnum.Ignore };
        modern.AddChild(UiArt.Backdrop());
        return modern;
    }

    private static Theme BuildTheme()
    {
        return UiArt.BuildTheme();
    }

    /// <summary>A full-screen dark background for a front-end screen (the modern look's shader background).</summary>
    public static ColorRect Backdrop() => UiArt.Backdrop();

    public static Label Title(string text, Color colour, int size = 40)
    {
        var label = new Label
        {
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
            Modulate = colour,
            LabelSettings = new LabelSettings { FontSize = size, FontColor = Colors.White, ShadowColor = new Color(0f, 0f, 0f, 0.8f), ShadowOffset = new Vector2(2f, 2f) },
        };
        // The modern titles: Inter, spaced out, capitals, a faint green glow.
        label.LabelSettings.Font = UiArt.TitleFont;
        label.LabelSettings.FontSize = Math.Max(12, (int)(size * 0.8f));
        label.LabelSettings.ShadowColor = UiArt.Accent with { A = 0.22f };
        label.LabelSettings.ShadowOffset = Vector2.Zero;
        label.LabelSettings.ShadowSize = 8;
        label.Uppercase = true;

        return label;
    }

    public static Button MenuButton(string text, Action pressed, string? name = null)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(320f, 44f), Name = name ?? text.Replace(" ", "", StringComparison.Ordinal) };
        button.Pressed += pressed;
        return button;
    }

    /// <summary>Shared, compact Help entry in the same viewport corner on menu and gameplay screens.</summary>
    public static Button HelpUtilityButton(Action pressed)
    {
        Button button = MenuButton("Help & feedback", pressed, "HelpFeedbackButton");
        button.Flat = true;
        button.TooltipText = "Guides and feature suggestions";
        button.CustomMinimumSize = new Vector2(0f, 36f);
        button.AddThemeFontSizeOverride("font_size", 18);
        button.AnchorLeft = button.AnchorRight = 1f;
        button.OffsetLeft = -244f;
        button.OffsetRight = -24f;
        button.OffsetTop = 24f;
        button.OffsetBottom = 60f;
        return button;
    }

    public static void AmberButton(Button button)
    {
        foreach (string state in new[] { "font_color", "font_hover_color", "font_focus_color", "font_pressed_color", "font_hover_pressed_color" })
            button.AddThemeColorOverride(state, HudK.MercColour);
    }

    /// <summary>A centred column of controls inside a margin.</summary>
    public static VBoxContainer CentreColumn(Control parent, float width = 520f)
    {
        var centre = new CenterContainer { Name = "Centre", AnchorRight = 1f, AnchorBottom = 1f };
        parent.AddChild(centre);
        var column = new VBoxContainer { Name = "Column", CustomMinimumSize = new Vector2(width, 0f) };
        column.AddThemeConstantOverride("separation", 10);
        centre.AddChild(column);
        return column;
    }
}
