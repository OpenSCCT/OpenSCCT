using OpenScct.Core;
using OpenScct.Game.Devices;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

/// <summary>
/// SBase.SHelpPath: a help arrow or info mesh along a map's routes, local to each machine (spec/devices/help-path.md).
/// The options toggle calls <see cref="Visible"/> on each (SPlayerController.ShowHelpPath).
/// </summary>
public partial class SHelpPath
{
    /// <summary>Shown when the profile has in-game help on (<see cref="IProfileOptions.DisplayHelpInGame"/>).</summary>
    [Uc("SBase.SHelpPath.PostBeginPlay", Sha1 = "5832d0cf4410286f0f411a58eb1ebead3ee39d3a")]
    [PortOf("uc:SBase.SHelpPath:PostBeginPlay", Spec = "spec/devices/help-path.md#rules")]
    protected override void PostBeginPlay() => bHidden = !DisplayHelpInGame(XLevel);

    /// <summary>The local profile's bDisplayHelpInGame, from the profile object or the profile options.</summary>
    public static bool DisplayHelpInGame(Level? level) =>
        level?.GetService<IDeviceHooks>()?.GetPlayerProfile() is { } profile
            ? profile.bDisplayHelpInGame
            : level?.GetService<IProfileOptions>()?.DisplayHelpInGame ?? false;

    /// <summary>Shows or hides the help mesh.</summary>
    [Uc("SBase.SHelpPath.Visible", Sha1 = "7885fc55eae84c9a7318f912fe79590da89a302c")]
    [PortOf("uc:SBase.SHelpPath:Visible", Spec = "spec/devices/help-path.md#rules")]
    public void Visible(bool bVisible) => bHidden = !bVisible;
}
