using OpenScct.Game.Devices;

namespace OpenScctGame.Options;

/// <summary>The profile options the script reads in play (<see cref="IProfileOptions"/>), always current.</summary>
public sealed class SettingsProfileOptions : IProfileOptions
{
    public bool ObjectiveSounds => SettingsStore.Current.ObjectiveSounds;

    public byte SelectedMouse => SettingsStore.Current.WheelSelectsGadgets ? (byte)0 : (byte)1;

    public bool DisplayHelpInGame => Tutorials.TutorialProfile.DisplayHelpInGame;


    public bool OfflineSession => Play.Session.PlaySession.OfflineSessionRunning;
}
