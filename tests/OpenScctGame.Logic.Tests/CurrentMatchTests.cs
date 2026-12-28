using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

public sealed class CurrentMatchTests
{
    [Theory]
    [InlineData("TestBox", "TestBox")]
    [InlineData("C:\\Users\\PrivateName\\Converted\\Maps\\AquaE.json", "AquaE.json")]
    [InlineData("/home/private-name/maps/TestBox.tscn", "TestBox.tscn")]
    [InlineData("res://maps/AquaE.json", "AquaE.json")]
    [InlineData("Clocktower.v2", "Clocktower.v2")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void TheMapIsNamedWithoutItsFolder(string? input, string? expected) =>
        Assert.Equal(expected, CurrentMatch.MapId(input));
}
