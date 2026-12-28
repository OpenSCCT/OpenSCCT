using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using OpenScct.Bots;
using OpenScct.Maps;
using Xunit;

namespace OpenScct.Integration.Tests;

// Options > General > Disk space.
public sealed class StorageClearTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("openscct-storage-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Put(string relative, int bytes)
    {
        string path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    [Fact]
    public void Clearing_maps_takes_only_downloaded_ones_and_leaves_needed_shared_and_hand_placed_ones()
    {
        foreach (string code in new[] { "One", "Two", "Lobby", "Mine" }) Put($"svmap/{code}/sim/data.bin", 100);
        Put("shared/x.bin", 10);
        File.WriteAllText(Path.Combine(_root, "installed.json"), """
            [{"id":"stock/One","code":"One"},{"id":"stock/Two","code":"Two"},{"id":"stock/Lobby","code":"Lobby"},{"id":"shared/s","code":"s"}]
            """);
        using var http = new HttpClient();
        var store = new ContentStore(_root, http);

        Assert.Equal(200, store.InstalledMapBytes(c => c == "Lobby"));
        Assert.Equal((2, 0), store.ClearMaps(c => c == "Lobby"));

        Assert.Equal(["Lobby", "Mine"], Directory.GetDirectories(Path.Combine(_root, "svmap")).Select(Path.GetFileName).Order());
        Assert.Equal(["shared/s", "stock/Lobby"], store.Installed().Select(c => c.Id).Order());
        Assert.True(File.Exists(Path.Combine(_root, "shared", "x.bin")));
        Assert.Empty(Directory.GetDirectories(Path.Combine(_root, ".staging")));
        Assert.Equal(0, store.InstalledMapBytes(c => c == "Lobby"));
    }

    [Fact]
    public void A_map_in_use_stays_whole_and_stays_listed()
    {
        if (!OperatingSystem.IsWindows()) return; // Elsewhere an open file does not hold its folder.
        string open = Put("svmap/One/a.bin", 5);
        File.WriteAllText(Path.Combine(_root, "installed.json"), """[{"id":"stock/One","code":"One"}]""");
        using var http = new HttpClient();
        var store = new ContentStore(_root, http);
        using (File.OpenRead(open)) Assert.Equal((0, 1), store.ClearMaps());
        Assert.True(File.Exists(open));
        Assert.Single(store.Installed());
    }

    [Fact]
    public void Clearing_navigation_takes_graphs_and_packs_and_no_other_file()
    {
        string cache = Path.Combine(_root, "nav");
        Put("nav/a.svmnav", 30);
        Put("packs/bot-nav/b.zip", 12);
        string other = Put("nav/notes.txt", 7);
        string packs = Path.Combine(_root, "packs");

        Assert.Equal(42, BotNavStorage.Bytes(cache, packs));
        Assert.Equal(0, BotNavStorage.Clear(cache, packs));
        Assert.Equal(0, BotNavStorage.Bytes(cache, packs));
        Assert.True(File.Exists(other));
        Assert.Equal(0, BotNavStorage.Bytes(string.Empty, Path.Combine(_root, "none")));
    }
}
