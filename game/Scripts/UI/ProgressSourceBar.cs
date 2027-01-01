using Godot;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>Switches three pages between the account's progress and this PC's. They share the choice.</summary>
public static class ProgressSourceBar
{
    private static bool? _chosen;

    /// <summary>Whether the pages show this PC's progress. Always true when signed out.</summary>
    public static bool Offline
    {
        get => _chosen ?? !AccountSettings.Current.SignedIn;
        set => _chosen = value;
    }

    /// <summary>Whether the current session belongs to an account. Offline looks are not worn in it.</summary>
    public static bool InOnlineSession(SceneTree tree) =>
        tree.Root.GetNodeOrNull<OnlineService>(OnlineService.NodeName)?.Client is not null && !OfflineProgressStore.InOfflineSession;

    /// <summary>Switches to the current session's progress. Outside one it keeps the choice.</summary>
    public static void FollowSession(SceneTree tree)
    {
        if (tree.Root.GetNodeOrNull<OnlineService>(OnlineService.NodeName)?.Client is not null)
        {
            _chosen = OfflineProgressStore.InOfflineSession;
        }
    }
}
