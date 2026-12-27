using System.Collections.Generic;
using System;
using System.Linq;
using Godot;
using OpenScct.Game.GameFlow;
using OpenScct.Provenance;
using OpenScct.Server;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>
/// Spy or Mercenary Tutorial Maps (GUI.Tuto_MapsList): one row per tutorial map of the side, a tick when it is done
/// (the profile's GetMapTutorialDone; the exam row ticks with bExamDone) and its name; pressing a row plays that map
/// alone as the side. The spy page lists four tutorials and the exam; the merc page shows rows 1, 3 and 4 of the
/// page (Movements and Basic Actions, Objectives, Alarms...) for its three maps.
/// </summary>
public partial class TutorialMapsScreen : MenuPage
{
    public const string Section = "Tuto_MapsList";

    protected override bool CenterBodyVertically => true;
    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    /// <summary>The page's caption control for each map of a side (Tuto_MapsList.RefreshPage: the merc page hides rows 2 and 5).</summary>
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
