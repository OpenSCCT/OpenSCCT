using System;

namespace OpenScctGame.Options;

/// <summary>
/// The on and off switches of the HUD's areas (Options, HUD, "HUD areas"). An area with a place in the HUD editor is
/// switched by the editor's own per-role visibility, so both pages always agree; the helpers here read and write it as
/// one choice.
/// </summary>
public static class HudAreas
{
    public const string Modern = "Modern", Classic = "Classic", Off = "Off";
    public const string Both = "On", SpyOnly = "Spy only", MercOnly = "Mercenary only";

    public static readonly string[] EventLogs = [Modern, Classic, Off];
    public static readonly string[] Roles = [Both, SpyOnly, MercOnly, Off];

    public static string Role(bool spy, bool merc) => (spy, merc) switch
    {
        (true, true) => Both, (true, false) => SpyOnly, (false, true) => MercOnly, _ => Off,
    };

    public static (bool Spy, bool Merc) Roled(string role) => (role is Both or SpyOnly, role is Both or MercOnly);

    /// <summary>Which roles see the HUD editor's <paramref name="element"/>.</summary>
    public static string Shown(GameSettings s, string element) => Role(Visible(s, false, element), Visible(s, true, element));

    /// <summary>Shows <paramref name="element"/> to the roles; its place, size and opacity stay as edited.</summary>
    public static void Show(GameSettings s, string element, string role)
    {
        (bool spy, bool merc) = Roled(role);
        Set(s, false, element, spy);
        Set(s, true, element, merc);
    }

    /// <summary>The location name: its own older switch and the editor's visibility together.</summary>
    public static string LocationShown(GameSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return s.ShowLocation ? Shown(s, "Location") : Off;
    }

    public static void ShowLocation(GameSettings s, string role)
    {
        ArgumentNullException.ThrowIfNull(s);
        s.ShowLocation = role != Off;
        Show(s, "Location", role);
    }

    /// <summary>Off is the modern feed hidden for both roles, which is what hiding it in the HUD editor always meant.</summary>
    public static string EventLog(GameSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return s.EventLog == Classic ? Classic : Shown(s, "Activity") == Off ? Off : Modern;
    }

    public static void SetEventLog(GameSettings s, string value)
    {
        ArgumentNullException.ThrowIfNull(s);
        s.EventLog = value == Classic ? Classic : Modern;
        Show(s, "Activity", value == Off ? Off : Both);
    }

    private static bool Visible(GameSettings s, bool merc, string element)
    {
        ArgumentNullException.ThrowIfNull(s);
        return !s.HudLayout.For(merc).TryGetValue(element, out HudElementSettings? e) || e.Visible;
    }

    private static void Set(GameSettings s, bool merc, string element, bool visible)
    {
        // An untouched area stays out of the layout, which keeps the stock drawing.
        if (Visible(s, merc, element) != visible) s.HudLayout.Element(merc, element).Visible = visible;
    }
}
