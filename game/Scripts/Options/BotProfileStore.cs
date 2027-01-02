using OpenScct.Server.Online;

namespace OpenScctGame.Options;

/// <summary>The saved bot profiles (docs/MENUS.md) in <c>user://bot-profiles.json</c>.</summary>
public static class BotProfileStore
{
    public const string FilePath = "user://bot-profiles.json";

    private static readonly LibraryStore<BotProfileLibrary> s_store = new(FilePath, "bot profiles", BotProfileLibrary.Examples, BotProfileLibrary.Empty,
        (string path, out string? problem) => new BotProfileFile(path).Load(out problem), (path, library) => new BotProfileFile(path).Save(library));

    public static BotProfileLibrary Current => s_store.Current;

    /// <inheritdoc cref="LibraryStore{T}.Problem"/>
    public static string? Problem => s_store.Problem;

    /// <inheritdoc cref="LibraryStore{T}.Reload"/>
    public static BotProfileLibrary Reload() => s_store.Reload();

    /// <inheritdoc cref="LibraryStore{T}.Save"/>
    public static bool Save(BotProfileLibrary library) => s_store.Save(library);
}
