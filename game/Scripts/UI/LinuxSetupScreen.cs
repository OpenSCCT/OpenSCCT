using System;
using Godot;
using OpenScct.Server;

namespace OpenScctGame.UI;

/// <summary>Direct desktop and Flatpak launches need the game files built by the native launcher.</summary>
public partial class LinuxSetupScreen : Control
{
    public static bool Needed => !ContentPaths.SteamBaseReady;

    public override void _Ready()
    {
        Name = "LinuxSetup";
        BuildLight();
    }
}
