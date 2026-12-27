using System.Text;
using Godot;
using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScct.Server.Online;
using OpenScctGame.Online;

namespace OpenScctGame.UI;

/// <summary>
/// Joining a server and changing maps. Joining: what the visit is trying (direct, NAT punch, relay). Going
/// to a round: the original's loading page (GUI.loading.InitBackground): "Loading...", the map's loading picture for
/// the player's side (SMapSettings' loading textures, <see cref="MapImages.Loading"/>), the mode's picture and name
/// (common L_Story, L_diskhunt, L_Death), and the map's explanation of the mode for the player's side
/// (SMapSettings.ModesStrings ExplicationModeSpy / ExplicationModeSentry). The online service moves on to the lobby,
/// the round or the main menu by itself.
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

    /// <summary>The map's words for the mode, for the local player's side (loading.InitBackground).</summary>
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
