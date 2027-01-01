using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Objectives;

/// <summary>
/// Calls from the objectives into the game rules (spec/game). <see cref="ObjectiveHostLocal"/> is the default.
/// </summary>
public interface IObjectiveHost
{
    /// <summary><c>SGameInfo.AddPoint(0, Scorer, ActionIndex)</c>.</summary>
    void AddPoint(Controller? Scorer, int ActionIndex);

    /// <summary>SGameInfo.NotifyObjectiveTaken: jingle, score broadcast time and the end check.</summary>
    void NotifyObjectiveTaken(SObjective Objective);
}

/// <summary><see cref="IObjectiveHost"/> over the level's SGameInfo; nothing happens in a level without one.</summary>
public sealed class ObjectiveHostLocal : IObjectiveHost
{
    public static readonly ObjectiveHostLocal Instance = new();

    private ObjectiveHostLocal()
    {
    }

    [Provenance(ProvenanceKind.Decoded, "missions.md rule 25: AddPoint(0, Scorer, AP_A_TakeObjective)")]
    public void AddPoint(Controller? Scorer, int ActionIndex)
    {
        if (Scorer?.Level.Game is SGameInfo game)
        {
            game.AddPoint(0, Scorer as PlayerController, ActionIndex);
        }
    }

    public void NotifyObjectiveTaken(SObjective Objective) => (Objective.Level.Game as SGameInfo)?.NotifyObjectiveTaken(Objective);
}
