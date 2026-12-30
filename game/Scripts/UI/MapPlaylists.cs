using System;
using System.Collections.Generic;
using OpenScct.Server;

namespace OpenScctGame.UI;

/// <summary>Map groups as the menus use them: the arrows' filter and the name shown.</summary>
public static class MapPlaylists
{
    /// <summary>
    /// The Choose Map arrows' filter for a group name (<see cref="CreateSessionModel.MapFilter"/>): its maps, or null
    /// for "All" and unknown names.
    /// </summary>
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

    /// <summary>What a host's playlist can be filled from: the catalogue's playlists with a map installed here, then the map groups.</summary>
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

    /// <summary>The playlist's name as the list shows it ("All" is every installed map).</summary>
    public static string Title(MapPlaylist p) => p.Name == MapCatalog.AllMapsPlaylist ? "All installed maps" : p.Name;
}
