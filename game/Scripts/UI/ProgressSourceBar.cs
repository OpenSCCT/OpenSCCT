using System;
using Godot;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The switch between the account's progress and the progress kept on this PC, on the Armoury, Player stats and
/// Achievements pages. The choice is kept while the game runs, so the three pages agree.
/// </summary>
public partial class ProgressSourceBar : HFlowContainer
{
    private static bool? _chosen;

    private readonly Action _changed;

    /// <summary>The page shows the progress kept on this PC. A signed-out player has no other.</summary>
    public static bool Offline
    {
        get => _chosen ?? !AccountSettings.Current.SignedIn;
        set => _chosen = value;
    }

    public ProgressSourceBar(Action changed)
    {
        _changed = changed;
        Name = "ProgressSource";
        AddThemeConstantOverride("h_separation", 8);
        AddThemeConstantOverride("v_separation", 8);
        var group = new ButtonGroup();
        Add("Online (account)", "SourceOnline", offline: false, group);
        Add("Offline (this PC)", "SourceOffline", offline: true, group);
    }

    /// <summary>The session being played or waited in belongs to an account, bots or not: nothing chosen for offline play is worn in it.</summary>
    public static bool InOnlineSession(SceneTree tree) =>
        tree.Root.GetNodeOrNull<OnlineService>(OnlineService.NodeName)?.Client is not null && !OfflineProgressStore.InOfflineSession;

    /// <summary>Opens on the progress the session being played or waited in uses, or keeps the choice outside one.</summary>
    public static void FollowSession(SceneTree tree)
    {
        if (tree.Root.GetNodeOrNull<OnlineService>(OnlineService.NodeName)?.Client is not null)
        {
            _chosen = OfflineProgressStore.InOfflineSession;
        }
    }

    private void Add(string text, string name, bool offline, ButtonGroup group)
    {
        Button button = UiStyle.MenuButton(text, () =>
        {
            Offline = offline;
            _changed();
        }, name);
        button.ToggleMode = true;
        button.ButtonGroup = group;
        button.SetPressedNoSignal(Offline == offline);
        button.CustomMinimumSize = new Vector2(170f, 34f);
        button.AddThemeFontSizeOverride("font_size", 14);
        AddChild(button);
    }
}
