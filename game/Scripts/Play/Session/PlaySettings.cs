using SteamVersusMaps = OpenScct.Maps.SteamVersusMaps;
using System;
using System.Collections.Generic;
using System.Globalization;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Game.Modes;
using OpenScct.Game.SBase;
using OpenScct.Server;

namespace OpenScctGame.Play.Session;

/// <summary>The side the local player joins.</summary>
public enum PlaySide
{
    /// <summary>Team 0, the spies (SPawnAttaque).</summary>
    Spy,

    /// <summary>Team 1, the mercs (SPawnDefense).</summary>
    Merc,
}

/// <summary>Where the match rules come from.</summary>
public enum PlayRules
{
    /// <summary>
    /// A network match with the map's SMapSettings entry for the mode (spec/game/match-options.md rule 27). SteeE
    /// Story: 10 min, 4 spy and 3 merc lives, 10 s respawn.
    /// </summary>
    MapSettings,

    /// <summary>The editor's Play Level URL: GameMode 5, unlimited lives, no time limit (match-options.md rule 29).</summary>
    PlayLevel,
}

/// <summary>How the listen server runs next to the local client.</summary>
public enum PlayHostMode
{
    /// <summary>The dedicated server code on its own thread (<c>ListenServer</c>), as for online hosting.</summary>
    Thread,

    /// <summary>The server ticks on the caller's thread before the client, so runs are deterministic.</summary>
    Inline,
}

/// <summary>
/// A scripted route for a server bot (<c>--svm-route</c>, <see cref="OpenScct.Game.AI.RouteAi"/>). Stops are floor
/// points (<c>x,y,z</c>) or map ids. <paramref name="From"/> is its player start, null for any of its side's.
/// </summary>
public sealed record PlayRoute(IReadOnlyList<string> Stops, PlaySide Side, string? From, Action<string> Report)
{
    /// <summary>A stop's point (<c>x,y,z</c>), or null when it is not three numbers (a map id).</summary>
    public static FVector? Point(string stop)
    {
        ArgumentNullException.ThrowIfNull(stop);
        string[] c = stop.Split(',');
        return c.Length == 3 && float.TryParse(c[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
            float.TryParse(c[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) &&
            float.TryParse(c[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z)
            ? new FVector(x, y, z)
            : null;
    }
}

/// <summary>What <see cref="PlaySession"/> hosts and joins.</summary>
public sealed record PlaySettings
{
    /// <summary>Local player progression bound to the authoritative controller before its first spawn.</summary>
    public OpenScct.Game.Equipment.WeaponCareer? LocalWeaponCareer { get; init; }
    /// <summary>The SVMap folder name (<c>.content/svmap/&lt;Map&gt;</c>).</summary>
    public string Map { get; init; } = SteamVersusMaps.DefaultHostMap;

    public PlaySide Side { get; init; } = PlaySide.Spy;

    /// <summary>Game mode name as the map settings key it (Story, DiskHunt, Deathmatch).</summary>
    public string Mode { get; init; } = "Story";

    public PlayRules Rules { get; init; } = PlayRules.MapSettings;

    /// <summary>Use the shared responsive smoke field for this local match.</summary>
    public bool ResponsiveSmoke { get; init; }

    public PlayHostMode HostMode { get; init; } = PlayHostMode.Thread;

    public string PlayerName { get; init; } = "Player";

    /// <summary>
    /// Replication passes per second, 1 to 60 (<c>--svm-netrate=</c>). 0 uses the Enhanced profile's 60.
    /// </summary>
    public int NetRate { get; init; }

    public OpenScct.Net.NetProfile NetworkProfile { get; init; } = OpenScct.Net.NetProfile.Enhanced;

    public ulong MatchSeed { get; init; } = 1;

    /// <summary>Extra SVMap roots searched before the defaults.</summary>
    public string[] MapRoots { get; init; } = [];

    /// <summary>Server-side bots for the other slots (<c>--bots=3</c> gives a 2v2), 0 for none (docs/AI.md).</summary>
    public int Bots { get; init; }

    /// <summary>The host's customized bots, which <see cref="Bots"/> are drawn from side by side.</summary>
    public OpenScct.Server.Online.BotLineup BotLineup { get; init; } = OpenScct.Server.Online.BotLineup.Empty;

    /// <summary>A route bot added to <see cref="Bots"/>, or null (<see cref="PlayRoute"/>).</summary>
    public PlayRoute? Route { get; init; }

    /// <summary>The bots' difficulty preset (<c>--difficulty=easy|normal|hard|expert</c>).</summary>
    public string Difficulty { get; init; } = "normal";

    /// <summary>
    /// The player count for the map's match-size rules (<c>--players=6</c>, spec/additions/match-size-rules.md). 0
    /// counts the bots and the local player.
    /// </summary>
    public int MatchPlayers { get; init; }

    /// <summary>False lets players walk through terminals in a match with bots. Null or true follows the map.</summary>
    public bool? TerminalsBlockPlayers { get; init; }

    /// <summary>Simulated latency, jitter and loss (<see cref="PlayHostMode.Inline"/> only), or null.</summary>
    public OpenScct.Net.SimLinkProfile? SimLink { get; init; }

    /// <summary>
    /// Uses the offline rules of a tutorial or Visit a Map instead of the map's entry: no time limit, unlimited lives,
    /// 5 s respawn (<see cref="MatchSetup.WithOfflineRules"/>).
    /// </summary>
    public bool OfflineRules { get; init; }

    /// <summary>Visit a Map: unlimited ammunition, gadget charges and gas mask air, with instant gear changes.</summary>
    public bool UnlimitedGear { get; init; }

    /// <summary>An offline test range always gets practice resources, time and lives.</summary>
    public PlaySettings ForLocalLaunch() => string.Equals(Map, "TestRange", StringComparison.OrdinalIgnoreCase)
        ? this with { OfflineRules = true, UnlimitedGear = true }
        : this;

    /// <summary>
    /// Where the local player first spawns (spec/additions/test-start.md), or null for a PlayerStart.
    /// </summary>
    public (FVector Location, FRotator Rotation)? StartAt { get; init; }

    /// <summary>Records the match as a demo into this folder (docs/DEMOS.md), or null for none.</summary>
    public string? DemoFolder { get; init; }

    /// <summary>The team index the login asks for.</summary>
    public int Team => Side == PlaySide.Spy ? 0 : 1;

    /// <summary>
    /// Story 5, DiskHunt 4, Deathmatch 6, MercDeathMatch 7, Extraction 1, Sabotage 2, Neutralization 3.
    /// </summary>
    public EGameMode GameMode => MapCatalog.ModeOfKey(Mode)
        ?? throw new ArgumentException($"Unknown mode '{Mode}' (Story, DiskHunt, Deathmatch, MercDeathMatch, Extraction, Sabotage, Neutralization).");

    /// <summary>The map URL options the game rules start with (InitGame).</summary>
    public string GameOptions(GameplayDoc gameplay)
    {
        ArgumentNullException.ThrowIfNull(gameplay);
        string mode = ((byte)GameMode).ToString(CultureInfo.InvariantCulture);
        // Do not count players at the round start: the bots log in first, and in Play Level the first login starts the
        // match.
        int count = MatchPlayers > 0 ? MatchPlayers : Bots + (Route is null ? 1 : 2);
        string players = "?SvmMatchPlayers=" + count.ToString(CultureInfo.InvariantCulture);
        if (UnlimitedGear) players += "?MaxPlayers=24";
        if (Rules == PlayRules.PlayLevel)
        {
            return $"?GameMode={mode}?Team={Team}?Editeur=true?SvmResponsiveSmoke={(ResponsiveSmoke ? 1 : 0)}{players}";
        }

        // The untouched match creation page for the mode (spec/game/game-modes.md rules 1 to 5), launched from the
        // lobby (match-options.md rule 27).
        return Setup(gameplay).GameOptions(1) + "?SvmSidearms=0?SvmRifles=0?SvmResponsiveSmoke=" + (ResponsiveSmoke ? "1" : "0") + players;
    }

    /// <summary>The host's settings the rules read (disk counts). Null with the Play Level rules.</summary>
    public USPersistentData? HostSettings(GameplayDoc gameplay)
    {
        ArgumentNullException.ThrowIfNull(gameplay);
        return Rules == PlayRules.PlayLevel ? null : Setup(gameplay).ToPersistentData();
    }

    private MatchSetup Setup(GameplayDoc gameplay)
    {
        // Map rules otherwise retain the stock four-player cap and reject the local player after a larger bot
        // roster has joined. Layout overrides may be smaller than the roster (testing a small-match layout).
        int capacity = Math.Max(4, Math.Max(MatchPlayers, Bots + (Route is null ? 1 : 2)));
        MatchSetup setup = MatchSetup.Defaults(PlayMapLoader.MapSettingsOf(Map, gameplay), GameMode, Map, maxPlayers: capacity);
        return OfflineRules ? setup.WithOfflineRules() : setup;
    }

    /// <summary>The local player's offline cosmetics on <see cref="Side"/>.</summary>
    public OpenScct.Net.Cosmetics.CosmeticLook Look { get; init; }

    /// <summary>The login options of the local player.</summary>
    public string LoginOptions =>
        string.Create(CultureInfo.InvariantCulture, $"?Name={PlayerName}?Team={Team}") +
        (Look.IsDefault ? string.Empty : "?SvmLook=" + Look.ToHex()) +
        (Rules == PlayRules.PlayLevel ? "?Editeur=true" : string.Empty);
}
