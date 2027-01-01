using OpenScct.Game.SBase;

namespace OpenScct.Game.Devices;

/// <summary>
/// The player profile choices the script reads during play (SPlayerProfile), taken from the settings file. Read only
/// for this machine's own player (<see cref="SPlayerController.LocalProfileOptions"/>).
/// </summary>
public interface IProfileOptions
{
    /// <summary>bObjectiveSounds: the objective jingles play (default on).</summary>
    bool ObjectiveSounds { get; }

    /// <summary>SelectedMouse: 0 makes the mouse wheel change gadgets, 1 makes it toggle walk and run.</summary>
    byte SelectedMouse { get; }

    /// <summary>bDisplayHelpInGame: show the map's help paths and hints (on for Visit a Map, tutorials.md).</summary>
    bool DisplayHelpInGame => false;

    /// <summary>
    /// This machine plays offline. The original shows zone hints (SZoneTips) only in a standalone game.
    /// </summary>
    bool OfflineSession => false;
}
