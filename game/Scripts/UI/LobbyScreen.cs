using Godot;
using System.Linq;
using OpenScctGame.Hud;

namespace OpenScctGame.UI;

/// <summary>The offline lobby: the player and bots. <see cref="LobbyRoomScreen"/> is the online one.</summary>
public partial class LobbyScreen : MenuPage
{
    public ILobbySession? Session { get; set; }

    public Button? SpyButton { get; private set; }

    public Button? MercButton { get; private set; }

    public Button? StartButton { get; private set; }

    public Button? BackButton { get; private set; }

    public override void _Ready()
    {
        BuildLightLobby();
    }

    public override void _ExitTree()
    {
        if (Session is not null)
        {
            Session.Changed -= Refresh;
        }
    }

    /// <summary>Rebuilds the player lists and the button states from the session.</summary>
    public void Refresh()
    {
        RefreshLight();
    }

    private void Back()
    {
        Session?.Leave();
        FrontEnd.ShowMainMenu(GetTree());
    }
}
