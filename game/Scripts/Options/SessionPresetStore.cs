using OpenScct.Server.Online;

namespace OpenScctGame.Options;

/// <summary>The session presets (docs/MENUS.md) in <c>user://session-presets.json</c>.</summary>
public static class SessionPresetStore
{
    public const string FilePath = "user://session-presets.json";

    private static readonly LibraryStore<SessionPresetLibrary> s_store = new(FilePath, "session presets", SessionPresetLibrary.Examples, SessionPresetLibrary.Empty,
        (string path, out string? problem) => new SessionPresetFile(path).Load(out problem), (path, library) => new SessionPresetFile(path).Save(library));

    public static SessionPresetLibrary Current => s_store.Current;

    /// <inheritdoc cref="LibraryStore{T}.Problem"/>
    public static string? Problem => s_store.Problem;

    /// <inheritdoc cref="LibraryStore{T}.Reload"/>
    public static SessionPresetLibrary Reload() => s_store.Reload();

    /// <inheritdoc cref="LibraryStore{T}.Save"/>
    public static bool Save(SessionPresetLibrary library) => s_store.Save(library);
}
