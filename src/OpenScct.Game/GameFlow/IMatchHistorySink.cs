namespace OpenScct.Game.GameFlow;

/// <summary>Optional recorder of round events on the server. Never changes game rules.</summary>
public interface IMatchHistorySink
{
    void Record(string kind, string text);
}
