using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Game.GameFlow;
using OpenScct.Server;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>The Training part of Learn, opened on one side, in the "In the light" look (docs/MENUS.md).</summary>
public partial class TutorialMapsScreen
{
    private LightTraining? _training;

    private void BuildLight()
    {
        BuildCanvas(responsive: true);
        _training = new LightTraining(this, PageCanvas, Team);
    }

    private void ProcessLight() => _training!.Process(LayoutSize);

    public override void _Input(InputEvent @event) => _training?.Input(@event);

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (_training is { } training) training.Escape(@event);
        else base._UnhandledKeyInput(@event);
    }

    public override void _ExitTree() => _training?.Release();

    /// <summary>The page's caption for a side's map.</summary>
    internal static string TitleOf(int team, int index)
    {
        int row = Rows[team][index];
        return TutorialText.Caption(Section, "TutoMap" + (row + 1) + ".Caption", RowFallback[row]);
    }

    internal static bool IsDone(int team, int index) => team == 0 && index == TutorialMaps.ExamIndex
        ? TutorialProfile.Current.ExamDone : TutorialProfile.Current.GetMapTutorialDone(index, team);

    /// <summary>A side's downloaded training maps, which are not among the original's.</summary>
    internal static IEnumerable<MapCatalogEntry> Added(int team) => MapImages.Default.GetCatalog().Where(e => e.Kind == MapKind.Training &&
        e.Id.StartsWith(team == 0 ? "TSP" : "TME", StringComparison.OrdinalIgnoreCase) && !TutorialMaps.Of(team).Contains(e.Id, StringComparer.OrdinalIgnoreCase));
}
