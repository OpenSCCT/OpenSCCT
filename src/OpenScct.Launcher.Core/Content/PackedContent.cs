using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Maps;

namespace OpenScct.Launcher.Content;

/// <summary>
/// Game files downloaded from OpenSCCT-Content (docs/CONTENT-PACKS.md) for a player without the original game. The
/// shared packs are required. Stock maps come with the first download, other maps on request.
/// </summary>
public static class PackedContent
{
    /// <summary>The shared packs the game cannot start a round without.</summary>
    public static IReadOnlyList<string> SharedIds { get; } = ["core", "chars", "audio"];

    /// <summary>The category whose maps come with the first download.</summary>
    public const string FirstCategory = "stock";

    /// <summary>Menu levels whose banks provide the main menu and lobby music, even though they have no game modes.</summary>
    public static IReadOnlyList<string> MenuMapCodes { get; } = ["Entry", "Lobby"];

    /// <summary>Every shared pack is installed (any version): enough to play.</summary>
    public static bool Installed(ContentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        IReadOnlyList<InstalledContent> installed = store.Installed();
        return SharedIds.All(id => installed.Any(c => c.IsShared && string.Equals(c.Code, id, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>The shared packs that are missing or older than the index's.</summary>
    public static IReadOnlyList<ContentSharedPack> SharedToFetch(ContentIndex index, ContentStore store)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(store);
        return index.Shared.Where(p => !store.HasShared(p)).ToList();
    }

    /// <summary>Offer the shared content update when its archive digest has changed and the catalogue is reachable.</summary>
    public static bool HasOnlineSharedUpdate(ContentIndex? index, ContentStore store) =>
        index is { FromOfflineCache: false } && SharedToFetch(index, store).Count > 0;

    /// <summary>
    /// The maps to fetch. A first download takes every stock map, except retail copies that the Enhanced set has under
    /// the same title. Later it only takes newer copies of installed maps, so a map the player removed stays removed.
    /// Entry and Lobby are always included because the front end needs their music.
    /// </summary>
    public static IReadOnlyList<ContentMap> MapsToFetch(ContentIndex index, ContentStore store, bool firstDownload)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(store);
        List<ContentMap> playable = index.PlayableMaps().ToList();
        IEnumerable<ContentMap> menus = MenuMapCodes.Select(code => index.FindMap(code)).OfType<ContentMap>()
            .Where(m => !store.Has(m));
        if (!firstDownload)
        {
            return playable.Where(m => !store.Has(m) && store.InstalledMap(m.Code) is not null).Concat(menus).DistinctBy(m => m.Code, StringComparer.OrdinalIgnoreCase).ToList();
        }

        List<ContentMap> stock = playable.Where(m => string.Equals(m.Category, FirstCategory, StringComparison.Ordinal)).ToList();
        return stock
            .Where(m => !IsRetailTwin(m, stock))
            .Where(m => !store.Has(m))
            .Concat(menus)
            .DistinctBy(m => m.Code, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>A stock map converted from a retail install whose title another stock map from the map repository has.</summary>
    private static bool IsRetailTwin(ContentMap map, IReadOnlyList<ContentMap> stock) =>
        string.Equals(map.SourceKind, RetailSource, StringComparison.Ordinal) &&
        stock.Any(o => !ReferenceEquals(o, map) &&
                       !string.Equals(o.SourceKind, RetailSource, StringComparison.Ordinal) &&
                       string.Equals(o.DisplayTitle, map.DisplayTitle, StringComparison.OrdinalIgnoreCase));

    /// <summary><c>source.kind</c> of a pack converted from a retail install.</summary>
    private const string RetailSource = "install";

    /// <summary>Bytes the fetch would download.</summary>
    public static long DownloadSize(IEnumerable<ContentSharedPack> shared, IEnumerable<ContentMap> maps) =>
        shared.Sum(p => p.Download.Size) + maps.Sum(m => m.DownloadSize());
}
