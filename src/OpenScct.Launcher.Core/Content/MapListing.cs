using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Launcher.Versioning;
using OpenScct.Maps;

namespace OpenScct.Launcher.Content;

public enum MapState { Available, Downloaded, UpdateAvailable, Unlisted }

/// <summary>A map of the catalogue and its downloaded copy, or a downloaded map the catalogue no longer lists.</summary>
public sealed record MapListing(ContentMap? Map, InstalledContent? Pack, MapState State)
{
    public string Code => Map?.Code ?? Pack!.Code;

    public string Title => CleanTitle(Map?.DisplayTitle ?? Pack!.Code);

    /// <summary>A map that is not one of the base maps, which come with the game files.</summary>
    public static bool IsExtra(string code) => !SteamVersusMaps.Contains(code);

    /// <summary>The newer game a map asks for, or null. Such a map is never downloaded: it would not start.</summary>
    public static SemVersion? Needs(ContentMap? map, SemVersion? game) =>
        map is { MinimumGame: { Length: > 0 } asked } && SemVersion.TryParse(asked, out SemVersion? minimum) && !(game >= minimum) ? minimum : null;

    /// <summary>Every extra map, paired with what <paramref name="store"/> has of it. Without an index, only the downloaded ones.</summary>
    public static IReadOnlyList<MapListing> Read(ContentIndex? index, ContentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        // A list edited by hand can name a code twice.
        Dictionary<string, InstalledContent> packs = store.Installed().Where(p => !p.IsShared && IsExtra(p.Code))
            .GroupBy(p => p.Code, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
        var all = new List<MapListing>();
        foreach (ContentMap map in index?.PlayableMaps().Where(m => IsExtra(m.Code)) ?? [])
        {
            // A map whose folder was deleted by hand is not downloaded any more.
            if (packs.Remove(map.Code, out InstalledContent? pack) && store.InstalledMap(map.Code) is null) pack = null;
            all.Add(new MapListing(map, pack, pack is null ? MapState.Available : store.Has(map, pack) ? MapState.Downloaded : MapState.UpdateAvailable));
        }

        all.AddRange(packs.Values.Select(p => new MapListing(null, p, MapState.Unlisted)));
        return all;
    }

    /// <summary>The downloaded maps the catalogue has a newer copy of. None from an offline list, whose downloads would fail.</summary>
    public static IReadOnlyList<ContentMap> Updates(ContentIndex? index, ContentStore store) =>
        index is null or { FromOfflineCache: true } ? [] : Read(index, store).Where(m => m.State == MapState.UpdateAvailable).Select(m => m.Map!).ToList();

    /// <summary>Tidies the decoration and spelling that map files carry in their titles; the catalogue keeps the original.</summary>
    public static string CleanTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        string[] words = title.Trim('*', '[', ']', '-', ' ').Split([' ', '_'], StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
        {
            words[i] = words[i] switch
            {
                "Ump" => "UMP",
                "Ps2" => "PS2",
                "Hq" => "HQ",
                "Enh" => "Enhanced",
                _ => words[i],
            };
        }

        return words.Length == 0 ? title : string.Join(' ', words);
    }
}
