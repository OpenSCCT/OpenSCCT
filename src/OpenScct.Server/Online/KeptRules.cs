using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenScct.Core;
using OpenScct.Game.SBase;

namespace OpenScct.Server.Online;

/// <summary>
/// What "Keep my rules" (docs/MENUS.md, "Create Session") remembers beside the session's own setup: the rules another
/// mode does not have, and the disks a smaller map had no room for. The game length, the series, the voice and the like
/// are in every setup and need no memory. Merc Deathmatch is a game without sides, so its lives and respawn are apart
/// from the other modes'. Immutable. A value nobody set yet is null, and the map gives it.
/// </summary>
public sealed record KeptRules
{
    public static KeptRules None { get; } = new();

    public int? SpyLives { get; init; }

    public int? MercLives { get; init; }

    public int? Respawn { get; init; }

    public int? Disks { get; init; }

    public int? DisksToWin { get; init; }

    public int? KillLimit { get; init; }

    public int? DeathmatchLives { get; init; }

    public int? DeathmatchRespawn { get; init; }

    /// <summary>These with the rules of a setup the host chose or plays.</summary>
    public KeptRules Remember(LobbySetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (setup.Mode == EGameMode.GM_MercDeathMatch)
            return this with { KillLimit = setup.ScoreLimit, DeathmatchLives = setup.MercLives, DeathmatchRespawn = setup.RespawnSeconds };
        KeptRules kept = this with { SpyLives = setup.SpyLives, MercLives = setup.MercLives, Respawn = setup.RespawnSeconds };
        if (setup.Mode != EGameMode.GM_DiskHunt || setup.DisksMax <= 0) return kept;
        // As many as the map has room for is not a wish for fewer.
        bool full = setup.Disks == setup.DisksMax && Disks > setup.Disks;
        return kept with
        {
            Disks = full ? Disks : setup.Disks,
            DisksToWin = setup.DisksToWin == setup.Disks && full && DisksToWin > setup.DisksToWin ? DisksToWin : setup.DisksToWin,
        };
    }

    /// <summary><paramref name="setup"/> on another map or in another mode with the host's rules, as far as the map allows.</summary>
    public LobbySetup On(LobbySetup setup, string map, EGameMode mode, USMapSettings? settings, int players)
    {
        ArgumentNullException.ThrowIfNull(setup);
        LobbySetup fresh = MapRules(setup, map, mode, settings, players) with { TimeLimit = setup.TimeLimit };
        if (mode == EGameMode.GM_MercDeathMatch)
        {
            return (fresh with
            {
                ScoreLimit = KillLimit ?? fresh.ScoreLimit, MercLives = DeathmatchLives ?? fresh.MercLives,
                RespawnSeconds = DeathmatchRespawn ?? fresh.RespawnSeconds,
            }).Clamped();
        }

        fresh = fresh with { SpyLives = SpyLives ?? fresh.SpyLives, MercLives = MercLives ?? fresh.MercLives, RespawnSeconds = Respawn ?? fresh.RespawnSeconds };
        if (mode == EGameMode.GM_DiskHunt && fresh.DisksMax > 0) fresh = fresh with { Disks = Disks ?? fresh.Disks, DisksToWin = DisksToWin ?? fresh.DisksToWin };
        return fresh.Clamped();
    }

    /// <summary>
    /// <paramref name="setup"/> on another map or in another mode with the map's own rules. The voice, the series, the bots,
    /// the alternate rules and the other choices about the session stay.
    /// </summary>
    public static LobbySetup MapRules(LobbySetup setup, string map, EGameMode mode, USMapSettings? settings, int players)
    {
        ArgumentNullException.ThrowIfNull(setup);
        LobbySetup own = LobbySetup.ForMap(map, mode, settings, players);
        return setup with
        {
            Map = map, Mode = mode, MaxPlayers = players, TimeLimit = own.TimeLimit, ScoreLimit = own.ScoreLimit,
            SpyLives = own.SpyLives, MercLives = own.MercLives, RespawnSeconds = own.RespawnSeconds,
            Disks = own.Disks, DisksToWin = own.DisksToWin, DisksMax = own.DisksMax,
            GamesInARow = setup.Revenge ? LobbySetup.RevengeGames : setup.GamesInARow,
        };
    }

    /// <summary>For the settings file.</summary>
    public string ToText() => string.Join(',', Values().Select(v => v?.ToString(CultureInfo.InvariantCulture) ?? string.Empty));

    public static KeptRules FromText(string? text)
    {
        int?[] v = [.. (text ?? string.Empty).Split(',').Select(t =>
            int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n <= byte.MaxValue ? n : (int?)null)];
        return v.Length != 8 ? None : new()
        {
            SpyLives = v[0], MercLives = v[1], Respawn = v[2], Disks = v[3], DisksToWin = v[4], KillLimit = v[5], DeathmatchLives = v[6], DeathmatchRespawn = v[7],
        };
    }

    private IEnumerable<int?> Values() => [SpyLives, MercLives, Respawn, Disks, DisksToWin, KillLimit, DeathmatchLives, DeathmatchRespawn];
}
