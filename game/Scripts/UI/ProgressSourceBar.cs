using System;
using Godot;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>Switches three pages between the account's progress and this PC's. They share the choice.</summary>
public partial class ProgressSourceBar : HFlowContainer
{
    private static bool? _chosen;

    private readonly Action _changed;

    /// <summary>Whether the pages show this PC's progress. Always true when signed out.</summary>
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
