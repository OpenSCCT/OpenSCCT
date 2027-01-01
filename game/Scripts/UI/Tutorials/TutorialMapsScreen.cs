using System;
using Godot;
using OpenScct.Game.GameFlow;
using OpenScct.Provenance;
using OpenScct.Server;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>
/// Spy or Mercenary Tutorial Maps (GUI.Tuto_MapsList). A row is ticked when its map is done (GetMapTutorialDone, or
/// bExamDone for the exam). Pressing it plays the map alone.
/// </summary>
public partial class TutorialMapsScreen : MenuPage
{
    public const string Section = "Tuto_MapsList";

    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    /// <summary>The page's row for each map. The merc page hides rows 2 and 5 (Tuto_MapsList.RefreshPage).</summary>
    [Provenance(ProvenanceKind.Decoded, "GUI.Tuto_MapsList.RefreshPage and ButtonClick: merc maps 0, 1, 2 on rows 0, 2, 3")]
    private static readonly int[][] Rows = [[0, 1, 2, 3, 4], [0, 2, 3]];

    private static readonly string[] RowFallback =
        ["Movements and Basic Actions", "Enhanced Reality", "Objectives", "Alarms, Isolations, and Gadgets", "Exam"];

    /// <summary>0 spies, 1 mercs.</summary>
    public int Team { get; init; }

    public static TutorialMapsScreen Show(SceneTree tree, int team) => FrontEnd.Show(tree, new TutorialMapsScreen { Team = team });

    [PortOf("uc:GUI.Tuto_MapsList:RefreshPage", Spec = "spec/game/tutorials.md#rules")]
    [PortOf("uc:GUI.Tuto_MapsList:ButtonClick", Spec = "spec/game/tutorials.md#rules")]
    public override void _Ready()
    {
        Name = Team == 0 ? "SpyTutorialMaps" : "MercTutorialMaps";
        BuildLight();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (_training is not null)
        {
            ProcessLight();
            return;
        }

        Fit();
    }

    private void Fit()
    {
    }
}
