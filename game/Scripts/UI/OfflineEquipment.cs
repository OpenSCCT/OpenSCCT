using Godot;
using OpenScctGame.Online;

namespace OpenScctGame.UI;

/// <summary>
/// "Unlock all equipment offline" (spec/additions/equipment-unlocks.md): the same saved choice as the Offline session box
/// of Create Session (<see cref="OnlineSettings.HostOffline"/>), offered where a player meets the lock. A session hosted
/// without the master opens all equipment for everyone in it. The choice is read when a session is created, so it never
/// changes one that is running, where others may already be playing by its rules.
/// </summary>
public static class OfflineEquipment
{
    public const string Label = "Unlock all equipment offline";

    /// <summary>For Options, whose help line shows about 120 characters in a 720p window: what it costs must fit.</summary>
    public const string OptionHelp = "Your next sessions are unlisted, LAN or direct address only. Rounds count on this PC, not for your account.";

    /// <summary>The choice for the sessions this player creates, saved when set.</summary>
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
