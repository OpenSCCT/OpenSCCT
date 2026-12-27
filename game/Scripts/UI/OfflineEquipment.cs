using System;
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

    public const string TradeOffs = "An offline session is not listed online. Friends can join only on your network or by direct address. "
        + "Its rounds count towards the progress kept on this PC instead of your account.";

    /// <summary>For Options, whose help line shows about 120 characters in a 720p window: what it costs must fit.</summary>
    public const string OptionHelp = "Your next sessions are unlisted, LAN or direct address only. Rounds count on this PC, not for your account.";

    public const string NextSession = "Starts with the next session you create. This one keeps its level limits. ";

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

    /// <summary>The box for a page that shows level locks, with what it costs under it. Saved when ticked.</summary>
    public static VBoxContainer Box()
    {
        var box = new VBoxContainer { Name = "OfflineEquipment", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 2);
        var check = new CheckBox { Name = "UnlockOffline", Text = Label, ButtonPressed = On };
        check.AddThemeFontSizeOverride("font_size", 14);
        check.Toggled += on => On = on;
        box.AddChild(check);
        var note = new Godot.Label { Name = "UnlockOfflineNote", Text = NextSession + TradeOffs, Modulate = UiStyle.Dim, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        note.AddThemeFontSizeOverride("font_size", 12);
        box.AddChild(note);
        return box;
    }
}
