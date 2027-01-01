using System;
using Godot;

namespace OpenScctGame.UI;

/// <summary>Moves between the front-end screens and frees the mouse pointer a round may have captured.</summary>
public static class FrontEnd
{
    public const string MainMenuScene = "res://Scenes/UI/MainMenu.tscn";
    public const string LobbyScene = "res://Scenes/UI/Lobby.tscn";
    public const string ResultsScene = "res://Scenes/UI/Results.tscn";

    public static MainMenu ShowMainMenu(SceneTree tree,
        [System.Runtime.CompilerServices.CallerMemberName] string caller = "",
        [System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        GD.Print($"SVM_MAIN_MENU from={tree.CurrentScene?.GetType().Name}; " +
            $"caller={System.IO.Path.GetFileName(source)}:{caller}");
        return Enter<MainMenu>(tree, MainMenuScene, null);
    }

    public static Control ShowOptions(SceneTree tree) => OpenScctGame.Options.OptionsMenu.Show(tree);

    /// <summary>Opens the Lobby Room for an online session, else the offline lobby.</summary>
    public static Control ShowLobby(SceneTree tree, ILobbySession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session is IOnlineLobbySession online
            ? Show(tree, new LobbyRoomScreen { Session = online })
            : Enter<LobbyScreen>(tree, LobbyScene, s => s.Session = session);
    }

    /// <summary>Shows a finished match's results. The play client calls this when the round ends.</summary>
    public static ResultsScreen ShowResults(SceneTree tree, MatchResult result) =>
        Enter<ResultsScreen>(tree, ResultsScene, s => s.Result = result ?? throw new ArgumentNullException(nameof(result)));

    /// <summary>Shows an online round's results, with the next-round and lobby choices.</summary>
    public static ResultsScreen ShowResults(SceneTree tree, MatchResult result, OpenScct.Server.Online.OnlineClient online) =>
        Enter<ResultsScreen>(tree, ResultsScene, s =>
        {
            s.Result = result ?? throw new ArgumentNullException(nameof(result));
            s.Online = online;
        });

    public static ServerBrowserScreen ShowServerBrowser(SceneTree tree) => Show(tree, new ServerBrowserScreen());

    /// <summary>Opens the server browser and starts a Discord Join to a listed server (docs/DISCORD.md).</summary>
    public static ServerBrowserScreen ShowServerBrowser(SceneTree tree, string discordMasterId) =>
        Show(tree, new ServerBrowserScreen { DiscordJoinId = discordMasterId });

    /// <summary>Opens the server browser and joins a listed server by its master id, to rejoin a round.</summary>
    public static ServerBrowserScreen ShowServerBrowser(SceneTree tree, string masterId, string name, string? password) =>
        Show(tree, new ServerBrowserScreen { DiscordJoinId = masterId, JoinIdName = name, JoinIdPassword = password });

    /// <summary>Opens the page for joining a server or changing maps.</summary>
    public static ConnectingScreen ShowConnecting(SceneTree tree, OpenScctGame.Online.OnlineService service) =>
        Show(tree, new ConnectingScreen { Service = service });

    public static JoinWithIpScreen ShowJoinWithIp(SceneTree tree) => Show(tree, new JoinWithIpScreen());

    public static AccountScreen ShowAccount(SceneTree tree) => Show(tree, new AccountScreen());

    public static StatsScreen ShowStats(SceneTree tree) => Show(tree, new StatsScreen());

    public static AchievementsScreen ShowAchievements(SceneTree tree) => Show(tree, new AchievementsScreen());

    public static ArmouryScreen ShowArmoury(SceneTree tree) => Show(tree, new ArmouryScreen());

    /// <summary>Opens Demos (docs/DEMOS.md).</summary>
    public static DemosScreen ShowDemos(SceneTree tree) => Show(tree, new DemosScreen());

    public static DemosScreen ShowMatchHistory(SceneTree tree) => Show(tree, new DemosScreen { StartWithHistory = true });

    /// <summary>Opens Content (docs/CONTENT-PACKS.md).</summary>
    public static ContentScreen ShowContent(SceneTree tree) => Show(tree, new ContentScreen());

    /// <summary>Opens Create Session.</summary>
    /// <param name="fromSessions">Opened from the Play page so Back goes there (the "In the light" look).</param>
    public static HostScreen ShowHost(SceneTree tree, bool fromSessions = false) => Show(tree, new HostScreen { FromSessions = fromSessions });

    /// <summary>Makes a screen built in code the current scene.</summary>
    public static T Show<T>(SceneTree tree, T screen)
        where T : Node
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(screen);
        OpenScctGame.Controls.Pointer.Release();
        Node? previous = tree.CurrentScene;
        tree.Root.AddChild(screen);
        tree.CurrentScene = screen;
        previous?.QueueFree();
        return screen;
    }

    /// <summary>Instantiates a screen scene, sets it up before it enters the tree and makes it current.</summary>
    public static T Enter<T>(SceneTree tree, string scene, Action<T>? setup)
        where T : Node
    {
        ArgumentNullException.ThrowIfNull(tree);
        T screen = GD.Load<PackedScene>(scene).Instantiate<T>();
        setup?.Invoke(screen);
        OpenScctGame.Controls.Pointer.Release();
        Node? previous = tree.CurrentScene;
        tree.Root.AddChild(screen);
        tree.CurrentScene = screen;
        previous?.QueueFree();
        return screen;
    }
}
