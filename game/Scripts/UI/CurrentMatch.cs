namespace OpenScctGame.UI;

/// <summary>The running match as the In-Game Menu describes it.</summary>
internal sealed record CurrentMatch(bool Replay, string? Map, string? Mode)
{
    /// <summary>The map's id from a launch argument, which may be a local path. Custom ids may contain dots.</summary>
    public static string? MapId(string? map)
    {
        if (string.IsNullOrWhiteSpace(map)) return null;
        string name = map.Trim().Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        return name.Length == 0 || name is "." or ".." ? null : name;
    }
}
