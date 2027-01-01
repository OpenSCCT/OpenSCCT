using System.Linq;
using OpenScctGame.Options;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

public sealed class PadVoiceBindingTests
{
    [Theory]
    [InlineData("voice")]
    [InlineData("teamvoice")]
    [InlineData("mute")]
    [InlineData("gear")]
    [InlineData("map")]
    [InlineData("er")]
    [InlineData("teammatenames")]
    [InlineData("screenshot")]
    public void AControllerCanRunTheActionAndNoButtonDoesByDefault(string id)
    {
        Assert.True(ControlActions.Direct(ControlActions.All.Single(a => a.Id == id)));
        foreach (bool merc in new[] { false, true })
            Assert.DoesNotContain(ControlActions.PadPrefix + id, PadSettings.DefaultButtons(merc).Values);
    }
}
