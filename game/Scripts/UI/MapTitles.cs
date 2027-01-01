using OpenScct.Server;

namespace OpenScctGame.UI;

/// <summary>The name every page shows for a map: the catalog's (docs/MAPS.md), else the map's id.</summary>
public static class MapTitles
{
    /// <summary>The map's name with its id. The round's own catalog comes first: it knows downloaded maps.</summary>
    public static string WithCode(MapCatalog? maps, string? id)
    {
        string name = maps is null ? id ?? string.Empty : Of(maps, id);
        if (string.Equals(name, id, System.StringComparison.OrdinalIgnoreCase) && !ReferenceEquals(maps, MapImages.Default))
        {
            name = Of(MapImages.Default, id);
        }

        return string.Equals(name, id, System.StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(id)
            ? name : $"{name} ({id})";
    }

    public static string Of(MapCatalog maps, string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return string.Empty;
        }

        return maps?.GetCatalogEntry(id)?.DisplayName is { Length: > 0 } name ? name : id;
    }
}
