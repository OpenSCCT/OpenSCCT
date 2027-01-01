using System;
using System.Collections.Generic;
using System.Linq;
using OpenScctGame.UI;

namespace OpenScctGame.Options;

/// <summary>The controller button that does an action, as the bindings page names it.</summary>
public static class PadNames
{
    private static readonly string[] Dpad = ["DpadUp", "DpadDown"];

    /// <summary>The button for a key layout command ("bUsing", "AltFire"), or null when no button does it.</summary>
    public static string? ForCommand(GameSettings settings, string command, bool merc)
    {
        ControlAction? action = ControlActions.All.FirstOrDefault(a => (merc ? a.Merc : a.Spy) && a.Matches(command));
        return (action is null ? null : ForAction(settings, action.Id, merc)) ?? Find(settings, command, merc);
    }

    /// <summary>The button for one of <see cref="ControlActions"/>, or null when no button does it.</summary>
    public static string? ForAction(GameSettings settings, string actionId, bool merc)
    {
        foreach (string assignment in Assignments(actionId, merc))
            if (Find(settings, assignment, merc) is { } name) return name;
        return ZoomOf(actionId) is { } zoom ? DpadZoom(settings, zoom, merc) : null;
    }

    private static IEnumerable<string> Assignments(string id, bool merc)
    {
        // A button's own action first: it can do two things.
        string? contextual = id switch
        {
            "altfire" => merc ? PadSettings.MercGadgetAction : PadSettings.SpyGadgetAction,
            "fire" when !merc => PadSettings.SpyFireAction,
            "breath" => PadSettings.MercGadgetAction,
            "wall" or "weaponlaser" => PadSettings.WallLaserAction,
            "crouch" => PadSettings.CrouchAction,
            _ => null,
        };
        if (contextual is not null) yield return contextual;
        if (ZoomOf(id) is { } zoom) yield return zoom;
        yield return ControlActions.PadPrefix + id;
        // Bindings saved before the independent actions hold the command itself.
        if (ControlActions.All.FirstOrDefault(a => a.Id == id) is { } action)
            foreach (string token in action.Tokens) yield return token;
    }

    /// <summary>The zoom views name the wheel for their zoom. A controller zooms with buttons.</summary>
    private static string? ZoomOf(string id) => id switch
    {
        "zoomin" or "wheelup" => "Action:zoomin",
        "zoomout" or "wheeldown" => "Action:zoomout",
        _ => null,
    };

    private static string? DpadZoom(GameSettings settings, string zoom, bool merc)
    {
        Dictionary<string, string> buttons = settings.Pad.ButtonsOf(merc);
        foreach (string control in Dpad)
            if (buttons.TryGetValue(control, out string? bound) && PadActionState.ZoomAction(control, bound) == zoom)
                return Name(settings, control, merc);
        return null;
    }

    private static string? Find(GameSettings settings, string assignment, bool merc)
    {
        Dictionary<string, string> buttons = settings.Pad.ButtonsOf(merc);
        foreach (string control in PadSettings.Controls)
            if (buttons.TryGetValue(control, out string? bound) && bound == assignment) return Name(settings, control, merc);
        return null;
    }

    private static string Name(GameSettings settings, string control, bool merc)
    {
        LookSettings look = settings.LookOf(merc, pad: true);
        return string.Join(" + ", control.Split('+').Select(part => part.EndsWith(":Hold", StringComparison.Ordinal)
            ? "Hold " + look.PhysicalControl(part[..^5]) : look.PhysicalControl(part))).Replace("Dpad", "D-pad ", StringComparison.Ordinal);
    }
}
