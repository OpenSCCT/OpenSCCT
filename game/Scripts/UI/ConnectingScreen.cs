using System.Text;
using Godot;
using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScct.Server.Online;
using OpenScctGame.Online;

namespace OpenScctGame.UI;

/// <summary>
/// The page for joining a server and changing maps. A join shows what is being tried (direct, NAT punch, relay). A map
/// change shows the original's loading page (GUI.loading.InitBackground): picture, mode name and explanation. The
/// online service moves on to the next page.
/// </summary>
public partial class ConnectingScreen : MenuPage
{
    public OnlineService? Service { get; set; }

    public override void _Ready()
    {
        Name = "Connecting";
        BuildLight();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        Refresh();
    }

    private void Refresh()
    {
        if (_view is not null)
        {
            RefreshLight();
            return;
        }
    }

    /// <summary>The map's explanation of the mode for the local player's side (loading.InitBackground).</summary>
    private static string Explanation(OnlineClient client, EGameMode mode)
    {
        if (client.Maps.GetMapSettings(client.Lobby.Setup.Map) is not { } settings)
        {
            return string.Empty;
        }

        int index = settings.SearchForGameMode(USMatchInfo.RulesModeFor(mode));
        if (index < 0 || index >= settings.ModesStrings.Count)
        {
            return string.Empty;
        }

        FGameModeInfoStrings words = settings.ModesStrings[index];
        return client.Lobby.Local?.Team == 1 ? words.ExplicationModeSentry : words.ExplicationModeSpy;
    }
}
