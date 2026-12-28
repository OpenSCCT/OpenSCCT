using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Provenance;
using OpenScctGame.Play.Session;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>
/// Tips (GUI.Tutorials_List and Tutorials_Tuto): the list of a side's tips with Switch Team; a tip shows its picture
/// (Tutorials_PC SPY_TutoNN / SENTRY_TutoNN), its legend and its explanation, the key tokens shown as the player's
/// keys; Next moves to the following tip, wrapping to the first.
/// </summary>
public partial class TipsScreen : MenuPage
{
    private const string ListSection = "Tutorials_List";
    private const string TipSection = "Tutorials_Tuto";
    protected override Vector2 ResponsiveReference => new(1600f, 900f);
    /// <summary>0 spies, 1 mercs.</summary>
    public int Team { get; init; }

    /// <summary>The tip shown, or -1 for the list.</summary>
    public int Tip { get; init; } = -1;

    public static TipsScreen Show(SceneTree tree, int team, int tip = -1) => FrontEnd.Show(tree, new TipsScreen { Team = team, Tip = tip });

    /// <summary>The list of a side (TitreExpliATT / TitreExpliDEF).</summary>
    public static IReadOnlyList<string> Titles(int team) => TutorialText.Array(ListSection, team == 0 ? "TitreExpliATT" : "TitreExpliDEF");

    public override void _Ready()
    {
        Name = "Tips";
        BuildLight();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        ProcessLight();
    }
}
