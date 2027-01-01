using System;
using Godot;
using OpenScct.Server;

namespace OpenScctGame.UI;

/// <summary>Shown when a desktop or Flatpak start has no game files. The launcher must build them first.</summary>
public partial class LinuxSetupScreen : Control
{
    public static bool Needed => !ContentPaths.SteamBaseReady;

    public override void _Ready()
    {
        Name = "LinuxSetup";
        BuildLight();
    }
}
