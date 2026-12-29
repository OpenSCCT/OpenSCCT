using OpenScct.Game.AI;
using Xunit;

namespace OpenScct.Game.Tests.AI;

public sealed class AiGoalLogTests
{
    [Fact]
    public void EndingsOfOneKindAreCountedTogether()
    {
        var log = new AiGoalLog();
        log.Add(new AiGoalEnding(1, AiGoalEnd.Left, "on the way", "hit"), 4f);
        log.Add(new AiGoalEnding(1, AiGoalEnd.Left, "on the way", "hit"), 6f);
        log.Add(new AiGoalEnding(1, AiGoalEnd.Done, "", ""), 12f);
        Assert.Equal(2, log.Count(1, AiGoalEnd.Left));
        Assert.Equal("hack left on the way: hit x2 10s; hack done x1 12s", log.Text(_ => "hack"));
    }
}
