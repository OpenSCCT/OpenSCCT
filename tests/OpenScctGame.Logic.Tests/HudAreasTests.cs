using OpenScctGame.Options;
using Xunit;

namespace OpenScctGame.Logic.Tests;

/// <summary>The HUD area switches: today's look by default, one state shared with the HUD editor, saved both ways.</summary>
public sealed class HudAreasTests
{
    [Fact]
    public void OlderProfilesKeepTheirHud()
    {
        GameSettings s = GameSettings.FromJson("""{"show_location":true}""");
        Assert.Equal(HudAreas.Modern, HudAreas.EventLog(s));
        Assert.Equal(HudAreas.Both, HudAreas.LocationShown(s));
        Assert.True(s.ShowObjectiveMarkers);
        Assert.True(s.ShowTeamPings);
        Assert.All(new[] { "Speak", "Coop", "Vision", "Chat", "Radar" }, id => Assert.Equal(HudAreas.Both, HudAreas.Shown(s, id)));
        Assert.Equal(HudAreas.Off, HudAreas.LocationShown(GameSettings.FromJson("""{"show_location":false}""")));
    }

    [Theory]
    [InlineData(HudAreas.Modern)]
    [InlineData(HudAreas.Classic)]
    [InlineData(HudAreas.Off)]
    public void EventLogSurvivesSavingFromAnyState(string value)
    {
        foreach (string before in HudAreas.EventLogs)
        {
            var s = new GameSettings();
            HudAreas.SetEventLog(s, before);
            HudAreas.SetEventLog(s, value);
            Assert.Equal(value, HudAreas.EventLog(GameSettings.FromJson(s.ToJson())));
        }
    }

    [Fact]
    public void AnUnknownEventLogIsModern() =>
        Assert.Equal(HudAreas.Modern, HudAreas.EventLog(GameSettings.FromJson("""{"event_log":"Fancy"}""")));

    [Fact]
    public void AFeedHiddenInTheEditorReadsAsOff()
    {
        var s = new GameSettings();
        s.HudLayout.Element(false, "Activity").Visible = false;
        Assert.Equal(HudAreas.Modern, HudAreas.EventLog(s));
        s.HudLayout.Element(true, "Activity").Visible = false;
        Assert.Equal(HudAreas.Off, HudAreas.EventLog(s));
    }

    [Fact]
    public void ARoleSwitchIsTheEditorsVisibilityAndKeepsThePlace()
    {
        var s = new GameSettings();
        HudAreas.Show(s, "Radar", HudAreas.Both);
        Assert.Empty(s.HudLayout.Spy);
        s.HudLayout.Element(true, "Radar").X = .25f;
        HudAreas.Show(s, "Radar", HudAreas.SpyOnly);
        Assert.False(s.HudLayout.Merc["Radar"].Visible);
        Assert.Equal(.25f, s.HudLayout.Merc["Radar"].X);
        Assert.Equal(HudAreas.SpyOnly, HudAreas.Shown(s, "Radar"));
        HudAreas.Show(s, "Radar", HudAreas.MercOnly);
        Assert.Equal((false, true), (s.HudLayout.Spy["Radar"].Visible, s.HudLayout.Merc["Radar"].Visible));
    }

    [Fact]
    public void LocationTurnsBothItsSwitches()
    {
        var s = new GameSettings { ShowLocation = false };
        HudAreas.ShowLocation(s, HudAreas.MercOnly);
        Assert.True(s.ShowLocation);
        Assert.Equal(HudAreas.MercOnly, HudAreas.LocationShown(s));
        HudAreas.ShowLocation(s, HudAreas.Off);
        Assert.False(s.ShowLocation);
        HudAreas.ShowLocation(s, HudAreas.Both);
        Assert.Equal(HudAreas.Both, HudAreas.LocationShown(s));
    }
}
