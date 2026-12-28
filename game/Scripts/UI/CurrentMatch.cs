namespace OpenScctGame.UI;

/// <summary>What the In-Game Menu says about the match behind it.</summary>
internal sealed record CurrentMatch(bool Replay, string? Map, string? Mode)
{
    /// <summary>A map launch argument may be a local path. Only its last part names the map, dots in custom IDs included.</summary>
    public static string? MapId(string? map)
    {
        if (string.IsNullOrWhiteSpace(map)) return null;
        string name = map.Trim().Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        return name.Length == 0 || name is "." or ".." ? null : name;
    }
}
