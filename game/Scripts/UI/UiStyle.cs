using System;
using Godot;
using OpenScctGame.Hud;
using OpenScctGame.Hud.Magma;

namespace OpenScctGame.UI;

/// <summary>
/// The theme of the parts that are not menu pages: the panels of the hub, the status pages of a match and the HUD editor. The
/// menu pages use <see cref="UiLight"/>.
/// </summary>
public static class UiStyle
{
    /// <summary>The theme type variation of the map picker's tiles.</summary>
    public const string TileVariation = "MapTile";

    public static readonly Color Panel = new(0f, 0f, 0f, 0.55f);
    private static Theme? _theme;
    private static HudAssets? _assets;
    private static bool _loaded;

    public static Color Background => UiArt.Ink;

    public static Color Text => UiArt.Text;

    public static Color Dim => UiArt.TextDim;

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
        var backdrop = new Control { Name = "Backdrop", AnchorRight = 1f, AnchorBottom = 1f, MouseFilter = Control.MouseFilterEnum.Ignore };
        backdrop.AddChild(UiArt.Backdrop());
        return backdrop;
    }

    private static Theme BuildTheme()
    {
        return UiArt.BuildTheme();
    }

    public static Label Title(string text, Color colour, int size = 40)
    {
        var label = new Label
        {
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
            Modulate = colour,
            LabelSettings = new LabelSettings { FontSize = size, FontColor = Colors.White, ShadowColor = new Color(0f, 0f, 0f, 0.8f), ShadowOffset = new Vector2(2f, 2f) },
        };
        // Inter, spaced out, capitals, a faint green glow.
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
