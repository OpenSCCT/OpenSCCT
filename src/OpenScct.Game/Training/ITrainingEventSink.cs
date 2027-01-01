using OpenScct.Core.Engine;

namespace OpenScct.Game.Training;

/// <summary>Optional recording of outcomes on the server. Never show these labels to a policy.</summary>
public interface ITrainingEventSink
{
    void RecordEvent(string kind, Controller? actor = null, Controller? target = null,
        int? amount = null, string? detail = null, int? objectId = null);
}
