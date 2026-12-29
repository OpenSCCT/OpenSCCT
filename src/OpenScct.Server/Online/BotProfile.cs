using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using OpenScct.Core.Uc;
using OpenScct.Game.AI;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Net.Cosmetics;

namespace OpenScct.Server.Online;

/// <summary>
/// What the host chose for one bot, by its side (0 spies, 1 mercs) and its number on that side from 1. Every value may
/// be left out: the bot then has its usual name, the session's skill, a style of the game's choosing, traits that follow
/// both, the retail look and the usual kit. <see cref="Checked"/> makes anything that came from a client or a file safe to use.
/// </summary>
public sealed record BotProfile(byte Team, int Number)
{
    public const int MaxNameLength = OpenScct.Game.GameFlow.K.PlayerNameLength;

    public const int GadgetSlots = AlternateRules.MaxGadgetCount;

    private static readonly string[][] s_gadgets =
    [
        new STeamAttaquant().ClassInventory.Select(c => c.Path ?? string.Empty).Where(p => p.Length > 0 && !SpyCloak.IsLegacyGadget(p)).ToArray(),
        new STeamDefenseur().ClassInventory.Select(c => c.Path ?? string.Empty).Where(p => p.Length > 0).ToArray(),
    ];

    private static readonly string[] s_weapons =
        new STeamDefenseur().ClassWeapon.Select(c => c.Path ?? string.Empty).Where(p => p.Length > 0).ToArray();

    /// <summary>"" for the usual name (SpyBot1).</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Null for the session's Bot Skill.</summary>
    public AiSkill? Skill { get; init; }

    /// <summary>The play style, or null to leave it to the match.</summary>
    public AiStyle? Style { get; init; }

    /// <summary>The traits set by hand. The others follow the skill and the style.</summary>
    public AiTraits Traits { get; init; }

    public CosmeticLook Look { get; init; }

    /// <summary>A merc's primary by class path, or "" for the usual one.</summary>
    public string Weapon { get; init; } = string.Empty;

    /// <summary>The gadgets by class path joined with '+', or "" for the usual ones. Text, so that profiles compare by value.</summary>
    public string GadgetText { get; init; } = string.Empty;

    public IReadOnlyList<string> Gadgets => GadgetText.Length == 0 ? [] : GadgetText.Split('+');

    public CosmeticSide Side => Team == 0 ? CosmeticSide.Spy : CosmeticSide.Merc;

    public bool IsDefault => this == new BotProfile(Team, Number);

    /// <summary>The bot's kit for <c>Loadouts</c>, or null when it has the usual one.</summary>
    public BotGear? Gear => Weapon.Length == 0 && GadgetText.Length == 0 ? null
        : new BotGear(Team == 0, Weapon, GadgetText.Length == 0 ? null : Gadgets);

    public static bool IsSlot(int team, int number) => team is 0 or 1 && number is >= 1 and <= OnlineBotRoster.MaxCustomPerTeam;

    /// <summary>The gadgets a bot of a side can be given. The round's own limits apply when it spawns.</summary>
    public static IReadOnlyList<string> GadgetOptions(byte team) => s_gadgets[team & 1];

    public static IReadOnlyList<string> WeaponOptions => s_weapons;

    /// <summary>
    /// A name of letters, digits, spaces and _ - . ' only, at most <see cref="MaxNameLength"/> characters. Login
    /// options are cut at '?' and '=', and '#' marks a guest's tag, so none of them can be in a name.
    /// </summary>
    public static string CleanName(string? name) => CleanName(name, MaxNameLength);

    internal static string CleanName(string? name, int maxLength)
    {
        var sb = new StringBuilder(maxLength);
        foreach (char c in (name ?? string.Empty).Trim())
        {
            bool space = char.IsWhiteSpace(c);
            if (space ? sb.Length > 0 && sb[^1] != ' ' : char.IsLetterOrDigit(c) || c is '_' or '-' or '.' or '\'')
            {
                sb.Append(space ? ' ' : c);
            }

            if (sb.Length == maxLength)
            {
                break;
            }
        }

        return sb.ToString().Trim();
    }

    /// <summary>The profile with everything that does not exist, or does not belong to its side, back to the default.</summary>
    public BotProfile Checked()
    {
        string weapon = Team == 1 ? s_weapons.FirstOrDefault(w => Same(w, Weapon)) ?? string.Empty : string.Empty;
        var gadgets = new List<string>();
        foreach (string wanted in Gadgets)
        {
            if (gadgets.Count < GadgetSlots && Array.Find(s_gadgets[Team & 1], g => Same(g, wanted)) is { } known && !gadgets.Contains(known))
            {
                gadgets.Add(known);
            }
        }

        return this with
        {
            Name = CleanName(Name),
            Skill = Skill is { } skill && Enum.IsDefined(skill) ? skill : null,
            Style = Style is { } style && Enum.IsDefined(style) ? style : null,
            Traits = Traits.For(Team),
            Look = Look.Validate(Side, CosmeticUnlocks.All),
            Weapon = weapon,
            GadgetText = string.Join('+', gadgets),
        };
    }

    /// <summary>
    /// One word (no spaces), for the lobby line and the settings file. The traits come last and only where there are any:
    /// versions before them read the first eight fields and pass over the rest.
    /// </summary>
    public string ToText() => string.Join(',',
        Team.ToString(CultureInfo.InvariantCulture), Number.ToString(CultureInfo.InvariantCulture),
        Skill is { } skill ? ((int)skill).ToString(CultureInfo.InvariantCulture) : "-",
        Style is { } style ? ((int)style).ToString(CultureInfo.InvariantCulture) : "-",
        Look.ToHex(), Weapon, GadgetText, Uri.EscapeDataString(Name)) + (Traits.IsEmpty ? string.Empty : "," + Traits.ToText());

    /// <summary>Reads and checks a profile; null when <paramref name="text"/> names no bot.</summary>
    public static BotProfile? Parse(string? text)
    {
        string[] f = (text ?? string.Empty).Split(',');
        if (f.Length < 8 || Number(f[0]) is not { } team || Number(f[1]) is not { } number || !IsSlot(team, number))
        {
            return null;
        }

        return new BotProfile((byte)team, number)
        {
            Skill = Number(f[2]) is { } skill and >= 0 and <= byte.MaxValue ? (AiSkill)skill : null,
            Style = Number(f[3]) is { } style and >= 0 and <= byte.MaxValue ? (AiStyle)style : null,
            Look = CosmeticLook.ParseHex(f[4]),
            Weapon = f[5],
            GadgetText = f[6],
            Name = Uri.UnescapeDataString(f[7]),
            Traits = f.Length > 8 ? AiTraits.Parse(f[8]) : default,
        }.Checked();

        static int? Number(string field) =>
            int.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? v : null;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
