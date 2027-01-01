using System;
using System.Collections.Generic;
using OpenScct.Game.SBase;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Controls;

/// <summary>
/// The key of "Hide with \ACTION2" on the spectator page. The token means <c>FireMode | GadTorcheSwitch</c> and only
/// GadTorcheSwitch hides the HUD. Edited layouts and controllers send FireMode alone, so it stands for both while
/// spectating.
/// </summary>
public static class SpectatorHudKey
{
    public const string Command = "GadTorcheSwitch";
    public const string Partner = "bFireMode";

    /// <summary>Whether a press of a control with these actions must also run <see cref="Command"/>.</summary>
    public static bool Adds(SPlayerController? pc, IReadOnlyList<KeyAction> actions, InputBindings bindings)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(bindings);
        return pc?.IsSpectating() == true && Has(actions, Partner) && !Has(actions, Command) &&
            (bindings.Side == PlaySide.Spy || Hud.HudCommands.KeyOf(bindings, Command) is null);
    }

    private static bool Has(IReadOnlyList<KeyAction> actions, string name)
    {
        foreach (KeyAction a in actions)
        {
            if (a.Kind != KeyActionKind.Axis && a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }
}
