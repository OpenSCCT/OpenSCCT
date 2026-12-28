using System;
using Godot;
using OpenScct.Project;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>A responsive briefing dashboard with direct play routes and live, optional information.</summary>
public partial class MainMenu : MenuPage
{
    private Label? _status;
    private MenuDashboardService? _data;
    private IDisposable? _watch;
    private RejoinService? _rejoin;

    /// <summary>Restore information-card focus after returning from its details.</summary>
    public string? InitialFocus { get; init; }
    public Button? HostButton { get; private set; }
    public Button? FindButton { get; private set; }
    public Button? AccountButton { get; private set; }
    public Button? OptionsButton { get; private set; }
    public Button? HelpButton { get; private set; }
    internal ProjectLinkActions? HelpActions { get; init; }
    public Button? QuitButton { get; private set; }
    public Button? RejoinButton { get; private set; }
    public Button? WhatsNewButton { get; private set; }

    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    public override void _Ready()
    {
        BuildLightMenu();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        ProcessLight(delta);
    }

    public override void _ExitTree()
    {
        LeaveLight();
        _watch?.Dispose();
    }

    [OpenScct.Provenance.PortOf("uc:GUI.ConfirmQuitPage:YesButtonClick", Spec = "spec/game/lobby-and-match-creation.md#front-end-pages")]
    [OpenScct.Provenance.PortOf("uc:GUI.ConfirmQuitPage:NoButtonClick", Spec = "spec/game/lobby-and-match-creation.md#front-end-pages")]
    private void AskQuit()
    {
        const string section = "ConfirmQuitPage";
        ConfirmBox.Open(PageCanvas, new ConfirmBox
        {
            Name = "ConfirmQuit",
            Question = OpenScctGame.Tutorials.TutorialText.Lines(
                OpenScctGame.Tutorials.TutorialText.Caption(section, "LabelCaption", "Are you sure|you want to quit?")),
            NoCaption = OpenScctGame.Tutorials.TutorialText.Caption(section, "sBT_Cancel", "Cancel"),
            YesCaption = OpenScctGame.Tutorials.TutorialText.Caption(section, "sBT_Yes", "Quit Game").Trim(),
            Yes = () => GetTree().Quit(), No = () => QuitButton?.GrabFocus(),
        });
    }

    public void ShowStatus(string text)
    {
        if (_status is null) return;
        _status.Text = text;
        _status.Visible = !string.IsNullOrWhiteSpace(text);
    }
}
