using System;
using OpenScct.Core;
using OpenScct.Core.Uc;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScctGame.Hud;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Play;

/// <summary>Adds gear changes (spec/additions/gear-change.md) and profile choices to a loaded level.</summary>
public static class GearServices
{
    /// <summary>Adds the saved gear and profile choices. Only the local player reads them.</summary>
    public static void Install(Level level)
    {
        ArgumentNullException.ThrowIfNull(level);
        level.SetService<ILoadoutSource>(new SettingsLoadoutSource());
        level.SetService<IGearChangeFeedback>(new HudGearFeedback(level));
        level.SetService<OpenScct.Game.Devices.IProfileOptions>(new SettingsProfileOptions());
    }
}

/// <summary>The player's saved gear, read each time the server asks for it (spec/additions/gear-change.md).</summary>
public sealed class SettingsLoadoutSource : ILoadoutSource
{
    public ClassRef[] Gadgets(bool Spy) =>
        Array.ConvertAll(SettingsStore.Current.Loadout.GadgetsOf(Spy), p => p.Length == 0 ? default : new ClassRef(p));

    public ClassRef Weapon(bool Spy)
    {
        return Spy ? Loadouts.SpyWeapon : new ClassRef(MercPrimarySelection.SavedPreference(SettingsStore.Current.Loadout.MercWeapon));
    }
}

/// <summary>The server's answer to a gear change, shown in the local player's HUD message area.</summary>
public sealed class HudGearFeedback : IGearChangeFeedback
{
    private const int ShowSeconds = 4;

    private readonly Level _level;

    public HudGearFeedback(Level level)
    {
        _level = level;
    }

    public void GearChangeAnswered(GearChangeResult Result, float WaitSeconds)
    {
        if (_level.Info.LocalPlayerController?.myHUD is SHud hud)
        {
            HudMessages.AddMessageToStack(hud, GearMenuModel.ResultText(Result, WaitSeconds), ShowSeconds, 0);
        }
    }
}
