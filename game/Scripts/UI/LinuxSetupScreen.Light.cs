using System;
using Godot;
using OpenScct.Server;

namespace OpenScctGame.UI;

/// <summary>The setup page in the "In the light" look (docs/MENUS.md): the three steps in their order, and Quit.</summary>
public partial class LinuxSetupScreen
{
    private static readonly string[] Steps =
    [
        "Open the OpenSCCT launcher and select Godot under Modernisations.",
        "Choose your installed Steam copy of Splinter Cell Chaos Theory and build its game files.",
        "Reopen Godot when the build finishes.",
    ];

    /// <summary>Isolated runs: what is wrong with a chosen content folder.</summary>
    internal string? PreviewProblem { get; init; }

    private void BuildLight()
    {
        Theme = UiStyle.MenuTheme;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(new LightBackdrop());
        var canvas = new Control { Name = "Canvas", OversamplingWithScale = OversamplingWithScaleEnum.Enabled };
        AddChild(canvas);
        var column = new VBoxContainer { Name = "Setup", Alignment = BoxContainer.AlignmentMode.Center, AnchorBottom = 1f };
        canvas.AddChild(column);
        Label heading = Words("SetupHeading", "Set up OpenSCCT Godot", UiLight.Text, UiLight.Wide);
        column.AddChild(heading);
        Label why = Words("SetupWhy", "The launcher makes the game files once, from your own copy of the game.", UiLight.Note, null);
        column.AddChild(why);
        var lines = new VBoxContainer { Name = "SteamInstructions" };
        column.AddChild(lines);
        for (int i = 0; i < Steps.Length; i++)
        {
            var panel = new PanelContainer { Name = "Step" + (i + 1) };
            panel.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Panel, 20f, 12f));
            lines.AddChild(panel);
            var line = new HBoxContainer { Name = "Line" };
            line.AddThemeConstantOverride("separation", 18);
            panel.AddChild(line);
            Label number = UiLight.Label("Number", (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 26, UiLight.Text, UiLight.Bold);
            number.CustomMinimumSize = new Vector2(22f, 0f);
            line.AddChild(number);
            Label words = Words("Words", Steps[i], UiLight.Text, UiLight.Semi);
            words.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            words.VerticalAlignment = VerticalAlignment.Center;
            words.AddThemeFontSizeOverride("font_size", 19);
            line.AddChild(words);
        }

        if ((ShownProblem ?? LinuxSetupContent.OverrideProblem(ContentPaths.Root)) is { } problem) column.AddChild(Words("SetupProblem", problem, UiLight.Note, null));
        var quit = new LightButton("Quit", () => GetTree().Quit(), UiLight.Line) { Text = "Quit", Padding = 20f, SizeFlagsHorizontal = SizeFlags.ShrinkBegin, CustomMinimumSize = new Vector2(170f, 54f) };
        quit.AddThemeFontSizeOverride("font_size", 20);
        quit.Relight();
        column.AddChild(quit);
        Resized += Fit;
        Fit();
        quit.GrabFocus();

        static Label Words(string name, string text, Color colour, Font? font)
        {
            Label label = UiLight.Label(name, text, 18, colour, font);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            return label;
        }

        // As large as the menus on a big screen.
        void Fit()
        {
            float scale = Math.Max(1f, Math.Min(Size.X / 1280f, Size.Y / 720f));
            if (canvas.Scale.X != scale)
            {
                canvas.Scale = new Vector2(scale, scale);
                MenuPage.RedrawSoon(canvas);
            }

            canvas.Size = Size / scale;
            bool compact = canvas.Size.X < 1000f;
            float edge = compact ? 28f : 96f, width = Math.Min(720f, canvas.Size.X - (2f * edge));
            // On a wider screen than 16:9 the text comes in from the side as well, until it is in the middle.
            column.OffsetLeft = Math.Min((canvas.Size.X - width) * 0.5f, edge + Math.Max(0f, canvas.Size.X - 1280f));
            column.OffsetRight = column.OffsetLeft + width;
            column.AddThemeConstantOverride("separation", compact ? 16 : 22);
            lines.AddThemeConstantOverride("separation", compact ? 4 : 6);
            heading.AddThemeFontSizeOverride("font_size", compact ? 32 : 44);
        }
    }

    private string? ShownProblem => Online.AccountSettings.Isolated ? PreviewProblem : null;
}
