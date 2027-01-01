using Godot;
using OpenScctGame.Online;

namespace OpenScctGame.UI;

/// <summary>
/// "Unlock all equipment offline" (spec/additions/equipment-unlocks.md), the same choice as
/// <see cref="OnlineSettings.HostOffline"/>. Never changes a running session.
/// </summary>
public static class OfflineEquipment
{
    public const string Label = "Unlock all equipment offline";

    /// <summary>For Options. Keep it under about 120 characters, which is all the help line shows at 720p.</summary>
    public const string OptionHelp = "Your next sessions are unlisted, LAN or direct address only. Rounds count on this PC, not for your account.";

    /// <summary>The choice for this player's new sessions. Saved when set.</summary>
    public static bool On
    {
        get => OnlineSettings.Current.HostOffline;
        set
        {
            if (OnlineSettings.Current.HostOffline == value) return;
            OnlineSettings.Current.HostOffline = value;
            OnlineSettings.Current.Save();
        }
    }
}
