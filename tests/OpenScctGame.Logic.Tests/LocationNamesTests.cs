using OpenScctGame.Hud;
using Xunit;

namespace OpenScctGame.Logic.Tests;

/// <summary>The place names over the radar: working names become readable, authored names stay.</summary>
public sealed class LocationNamesTests
{
    [Theory]
    [InlineData("Map12", "Lobby2ndGauche", "Upper lobby, left wing")]
    [InlineData("map12", "ParkingLiftsGauche", "Parking lifts, left side")]
    [InlineData("RiveP", "VentiloSpawnMerc", "Mercenary spawn vent")]
    [InlineData("TSP22", "ZONE_OBJECTIF", "Objective area")]
    [InlineData("KrauU", "1st Floor Bathoom", "1st Floor Bathroom")]
    public void Known_maps_use_their_checked_names(string map, string raw, string shown) =>
        Assert.Equal(shown, LocationNames.Readable(map, raw));

    [Theory]
    [InlineData("2fGauche", "2nd floor, left")]
    [InlineData("1FDroite", "1st floor, right")]
    [InlineData("Lobby2ndGauche", "Lobby 2nd, left")]
    [InlineData("ZONE_OBJECTIF", "Objective")]
    [InlineData("CouloirNord", "Corridor, north")]
    [InlineData("couloir", "Corridor")]
    [InlineData("ServerRoom2", "Server room 2")]
    [InlineData("VIPLounge", "VIP lounge")]
    [InlineData("back_alley", "Back alley")]
    [InlineData("Gauche", "Left")]
    public void An_unknown_map_gets_a_readable_form(string raw, string shown)
    {
        Assert.Equal(shown, LocationNames.Readable("SomeNewMap", raw));
        Assert.Equal(shown, LocationNames.Readable(null, raw));
    }

    [Theory]
    [InlineData("M.E.D.")]
    [InlineData("Hi-Fi Showroom")]
    [InlineData("Boss's Office")]
    [InlineData("2nd Floor Lobby")]
    [InlineData("Caf\u00e9 Inside")]
    [InlineData("ICU")]
    [InlineData("Terrace")]
    [InlineData("Zone")]
    [InlineData("Objective A")]
    public void Authored_names_stay(string raw) => Assert.Equal(raw, LocationNames.Readable("SomeNewMap", raw));

    [Fact]
    public void Stray_spaces_go() => Assert.Equal("Door Hack", LocationNames.Readable("BankD", " Door  Hack "));
}
