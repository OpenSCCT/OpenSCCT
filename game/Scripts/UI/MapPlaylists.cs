using System;
using System.Collections.Generic;
using OpenScct.Server;

namespace OpenScctGame.UI;

/// <summary>The menus' map groups: names and filters.</summary>
public static class MapPlaylists
{
    /// <summary>The Choose Map arrows' filter for a map group. Null for "All" and unknown names.</summary>
    public static Func<string, bool>? FilterFor(MapCatalog maps, string? playlist)
    {
        ArgumentNullException.ThrowIfNull(maps);
        foreach (MapPlaylist p in maps.GetMapFilters())
        {
            if (p.Name != MapCatalog.AllMapsPlaylist && string.Equals(p.Name, playlist, StringComparison.OrdinalIgnoreCase))
            {
                var set = new HashSet<string>(p.Maps, StringComparer.OrdinalIgnoreCase);
                return set.Contains;
            }
        }

        return null;
    }

    /// <summary>Ready-made lists for a host: the catalogue's with an installed map, followed by the groups.</summary>
    public static IReadOnlyList<MapPlaylist> ReadyMade(MapCatalog maps)
    {
        ArgumentNullException.ThrowIfNull(maps);
        var ready = new List<MapPlaylist>();
        foreach (MapPlaylist list in (MapPlaylist[])[.. maps.GetPlaylists(), .. maps.GetMapFilters()])
        {
            if (list.Maps.Count > 0 && !ready.Exists(r => string.Equals(r.Name, list.Name, StringComparison.OrdinalIgnoreCase))) ready.Add(list);
        }

        return ready;
    }

    /// <summary>The name shown for a playlist. "All" is every installed map.</summary>
    public static string Title(MapPlaylist p) => p.Name == MapCatalog.AllMapsPlaylist ? "All installed maps" : p.Name;
}
