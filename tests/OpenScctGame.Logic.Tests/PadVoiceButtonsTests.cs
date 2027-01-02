using System.Collections.Generic;
using OpenScctGame.Options;
using Xunit;

namespace OpenScctGame.Logic.Tests;

public sealed class PadVoiceButtonsTests
{
    private readonly List<string> _sent = [];
    private readonly PadVoiceButtons _voice;

    public PadVoiceButtonsTests() => _voice = new PadVoiceButtons((id, _, pressed) => _sent.Add((pressed ? "+" : "-") + id));

    private void Tick(Dictionary<string, string> bindings, bool inMenu, params string[] down) =>
        _voice.Update(bindings, new HashSet<string>(down), 0.016, inMenu);

    [Theory]
    [InlineData("X", "Action:voice", "voice")]
    [InlineData("LB+X", "Action:teamvoice", "teamvoice")]
    public void AVoiceButtonTalksInAMenu(string control, string action, string id)
    {
        var bindings = new Dictionary<string, string> { [control] = action };
        Tick(bindings, true, control.Split('+'));
        Assert.Equal(["+" + id], _sent);
        Tick(bindings, true);
        Assert.Equal(["+" + id, "-" + id], _sent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpeningOrClosingAMenuDoesNotCutOffAHeldButton(bool menuFirst)
    {
        var bindings = new Dictionary<string, string> { ["X"] = "Action:voice" };
        Tick(bindings, menuFirst, "X");
        Tick(bindings, !menuFirst, "X");
        Assert.Equal(["+voice"], _sent);
        Tick(bindings, !menuFirst);
        Assert.Equal(["+voice", "-voice"], _sent);
    }

    [Theory]
    [InlineData("A")]
    [InlineData("B:Hold")]
    [InlineData("LB+DpadUp")]
    public void AButtonThatOperatesTheMenuTalksOnlyInPlay(string control)
    {
        var bindings = new Dictionary<string, string> { [control] = "Action:voice" };
        string[] down = control.Replace(":Hold", "").Split('+');
        for (int i = 0; i < 20; i++) Tick(bindings, true, down);
        Assert.Empty(_sent);
        Tick(bindings, false);
        for (int i = 0; i < 20; i++) Tick(bindings, false, down);
        Assert.Equal(["+voice"], _sent);
    }

    [Fact]
    public void ACombinationWithAnotherActionDoesNotTalk()
    {
        var bindings = new Dictionary<string, string> { ["X"] = "Action:voice", ["LB+X"] = "Action:select1" };
        Tick(bindings, false, "LB", "X");
        Assert.Empty(_sent);
    }

    [Fact]
    public void StoppingLetsGoAndWaitsForTheButtonToBeReleased()
    {
        var bindings = new Dictionary<string, string> { ["X"] = "Action:voice" };
        Tick(bindings, true, "X");
        _voice.Stop(new HashSet<string> { "X" });
        Tick(bindings, true, "X");
        Assert.Equal(["+voice", "-voice"], _sent);
        Tick(bindings, true);
        Tick(bindings, true, "X");
        Assert.Equal(["+voice", "-voice", "+voice"], _sent);
    }
}
