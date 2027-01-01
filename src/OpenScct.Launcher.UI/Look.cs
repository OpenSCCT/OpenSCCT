using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace OpenScct.Launcher.UI;

/// <summary>Colours, fonts and sizes. docs/LAUNCHER-DESIGN.md lists them.</summary>
internal static class Look
{
    public static readonly Color InkColor = Color.Parse("#10181b");
    public static readonly IBrush Ink = Brush("#10181b");
    public static readonly IBrush Panel = Brush("#f017222a");
    public static readonly IBrush PanelSolid = Brush("#17222a");
    public static readonly IBrush TabHover = Brush("#22313a");
    public static readonly IBrush Plain = Brush("#344954");
    public static readonly IBrush Edge = Brush("#7f98a2");
    public static readonly IBrush Paper = Brush("#eaf0e6");
    public static readonly IBrush PaperDown = Brush("#cfd9cd");
    public static readonly IBrush White = Brush("#ffffff");
    public static readonly IBrush Yellow = Brush("#ffd23f");
    public static readonly IBrush YellowHover = Brush("#ffe07a");
    public static readonly IBrush YellowDown = Brush("#f0c22e");
    public static readonly IBrush OnYellow = Brush("#1c1a10");
    public static readonly IBrush Track = Brush("#33454f");
    public static readonly IBrush TrackStripe = Brush("#425863");
    public static readonly IBrush SwitchOff = Brush("#5d727b");
    public static readonly IBrush Text = Brush("#eef3ee");
    public static readonly IBrush Note = Brush("#d5dfdd");
    public static readonly IBrush Quiet = Brush("#c3d0d2");
    public static readonly IBrush LinkNote = Brush("#dbe4e2");
    public static readonly IBrush OnPaperQuiet = Brush("#33444a");
    public static readonly IBrush FooterText = Brush("#a9bcc0");
    public static readonly IBrush SearchEdge = Brush("#7d9297");
    public static readonly IBrush Error = Brush("#ff9b8a");
    public static readonly IBrush ErrorDown = Brush("#f08673");
    public static readonly IBrush ErrorOnPaper = Brush("#9c2a18");
    public static readonly IBrush CaptionHover = Brush("#47808c96");

    public static readonly FontFamily Saira = new("avares://OpenScct.Launcher.UI/Fonts#Saira");
    /// <summary>In a folder of its own. Avalonia reads "Condensed" in a name as a width of Saira and would take the wide one beside it.</summary>
    public static readonly FontFamily Condensed = new("avares://OpenScct.Launcher.UI/Fonts/Condensed#Saira Condensed");

    public const double TitleHeight = 58;

    public static IBrush Brush(string colour) => new ImmutableSolidColorBrush(Color.Parse(colour));

    public static Label Words(string text = "", double size = 16, FontWeight weight = FontWeight.Normal, IBrush? colour = null)
    {
        var label = new Label { Text = text, FontSize = size, FontWeight = weight };
        if (colour is not null) label.Foreground = colour;
        return label;
    }

    /// <summary>The ring around a focused control, outside its edge.</summary>
    public static ITemplate<Control> Ring(double gap = 3) => new FuncTemplate<Control>(() => new Border
    {
        BorderBrush = Paper, BorderThickness = new Thickness(3), Margin = new Thickness(-gap - 3), IsHitTestVisible = false,
    });

    /// <summary>The ring for controls that touch the edge of the window.</summary>
    public static ITemplate<Control> InnerRing() => new FuncTemplate<Control>(() => new Border
    {
        BorderBrush = Paper, BorderThickness = new Thickness(3), Margin = new Thickness(3), IsHitTestVisible = false,
    });
}
