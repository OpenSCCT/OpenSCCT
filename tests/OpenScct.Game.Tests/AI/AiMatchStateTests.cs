using OpenScct.Game.AI;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>The bots' reading of the clock and the objectives left (docs/AI.md, "Match awareness").</summary>
public class AiMatchStateTests
{
    [Fact]
    public void NoClockOrNoObjectivesMeansNoHurry()
    {
        Assert.Equal(0f, AiMatchState.UrgencyOf(0f, float.PositiveInfinity, 3, 3));
        Assert.Equal(0f, AiMatchState.UrgencyOf(0.9f, 60f, 0, 0));
    }

    [Fact]
    public void SpiesHurryWhenTheClockRunsOut()
    {
        Assert.Equal(1f, AiMatchState.UrgencyOf(0.97f, 20f, 3, 1));
        Assert.True(AiMatchState.UrgencyOf(0.8f, 120f, 3, 2) > 0.5f);
    }

    [Fact]
    public void SpiesAheadOfTheClockTakeTheirTime()
    {
        Assert.True(AiMatchState.UrgencyOf(0.2f, 480f, 3, 1) < 0f);
        Assert.True(AiMatchState.UrgencyOf(0.7f, 180f, 3, 3) > AiMatchState.UrgencyOf(0.3f, 420f, 3, 3));
    }
}
