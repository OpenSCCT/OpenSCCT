using OpenScct.Game.AI;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Doors that stand open on the way (docs/AI.md): news once, not each time they come within reach again.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class OpenWayTests
{
    /// <summary>
    /// OrphE's ladder at (-1216, 1433): from its foot the open door was out of reach, from its head within reach. The spy
    /// turned round at both ends for half a minute.
    /// </summary>
    [Fact]
    public void ADoorThatComesAndGoesIsNewsOnce()
    {
        using BotScene s = BotScene.Start();
        var walker = new NavFollower(s.World, spy: true);
        walker.TakeOpen([7]);
        Assert.True(walker.NewWay);
        walker.NewWay = false;
        for (int i = 0; i < 6; i++)
        {
            s.Step(1.5f);
            walker.TakeOpen([]);
            Assert.False(walker.NewWay);
            s.Step(1.5f);
            walker.TakeOpen([7]);
            Assert.False(walker.NewWay, $"news again after {(i + 1) * 3} s");
        }

        // Another door is news, and so is the first one after a long time.
        walker.TakeOpen([7, 8]);
        Assert.True(walker.NewWay);
        walker.TakeOpen([]);
        walker.NewWay = false;
        s.Step(25f);
        walker.TakeOpen([7]);
        Assert.True(walker.NewWay);
    }
}
