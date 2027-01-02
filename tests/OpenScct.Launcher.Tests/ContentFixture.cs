using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.Install;
using OpenScct.Maps;

namespace OpenScct.Launcher.Tests;

/// <summary>OpenSCCT-Content in small: the shared packs, every base map and two more stock maps, served from memory.</summary>
internal sealed class ContentFixture : IDisposable
{
    public const string ExtraA = "ExtraA", ExtraB = "ExtraB";

    private readonly Dictionary<string, byte[]> _archives = [];
    private readonly Dictionary<string, string> _versions = [];

    public ContentFixture(LauncherPlatform? platform = null)
    {
        Dir = new TempDir();
        Layout = platform is null ? new LauncherLayout(Dir.Combine("root")) : new LauncherLayout(Dir.Combine("root"), platform);
        Handler = new FakeHandler(Respond);
        Http = new HttpClient(Handler);
        Packs = Open(Layout.Packs, Http);
        Queue = NewQueue();
        Content = NewContent();
    }

    public TempDir Dir { get; }
    public LauncherLayout Layout { get; }
    public FakeHandler Handler { get; }
    public HttpClient Http { get; }
    public ContentStore Packs { get; }
    public MapQueue Queue { get; }
    public GodotSteamContent Content { get; }

    /// <summary>Runs before an archive is answered, by name. A returned response is sent in its place.</summary>
    public Func<string, HttpResponseMessage?>? Before { get; set; }

    public bool InUse { get; set; }
    public long? Free { get; set; }

    /// <summary>The archives asked for since the last call, by name.</summary>
    public List<string> Asked { get; } = [];

    public GodotSteamContent NewContent() => new(Layout) { OpenStore = Open, InUseOverride = () => InUse, FreeSpaceOverride = _ => Free };

    public MapQueue NewQueue(Func<string?>? blocked = null) =>
        new(Packs, Path.Combine(Layout.Cache, "map-queue.json"), blocked) { FreeSpaceOverride = _ => Free };

    private static ContentStore Open(string root, HttpClient http) => new(root, http) { RetryDelay = TimeSpan.Zero };

    /// <summary>A new release of a pack or map.</summary>
    public void Change(string name) => _versions[name] = _versions.GetValueOrDefault(name, "1") + "1";

    public ContentIndex Index()
    {
        ContentSharedPack Shared(string id, params string[] contents) => new()
        {
            Id = id, Title = id, Version = "1", Contents = contents,
            Download = Archive(id, SteamContentInstall.RequiredFiles().Where(f => contents.Any(c => f == "shared/" + c || f.StartsWith("shared/" + c + "/", StringComparison.Ordinal)))
                .Select(f => f["shared/".Length..])),
        };
        ContentMap Map(string code)
        {
            ContentDownload full = Archive(code, ["sim/gameplay.json", "sim/collision.bin", "audio/audio.json", "render/world.glb"]);
            return new ContentMap { Id = "stock/" + code, Code = code, Title = code, Category = "stock", Version = "1", Full = full, Sim = full,
                Modes = code is "Entry" or "Lobby" ? [] : ["Story"] };
        }
        return new ContentIndex
        {
            Shared = [Shared("core", "classes.json", "render", "fx", "ui", "maps"), Shared("chars", "chars"), Shared("audio", "audio")],
            Maps = [.. SteamVersusMaps.All.Append(ExtraA).Append(ExtraB).Select(Map)],
        };
    }

    private ContentDownload Archive(string name, IEnumerable<string> files)
    {
        string version = _versions.GetValueOrDefault(name, "1");
        string url = $"https://example.test/{name}/{version}.zip";
        if (!_archives.TryGetValue(url, out byte[]? bytes))
        {
            using var memory = new MemoryStream();
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            {
                var listed = new Dictionary<string, object>();
                foreach (string file in files)
                {
                    byte[] data = Encoding.UTF8.GetBytes($"{name} {version} {file}");
                    Write(zip, file, data);
                    listed[file] = new { size = data.Length, sha256 = Builds.Sha256(data) };
                }
                if (name is not ("core" or "chars" or "audio")) Write(zip, "manifest.json", JsonSerializer.SerializeToUtf8Bytes(new { files = listed }));
            }
            _archives[url] = bytes = memory.ToArray();
        }
        return new ContentDownload(url, bytes.Length, Builds.Sha256(bytes));

        static void Write(ZipArchive zip, string name, byte[] data)
        {
            using Stream stream = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
            stream.Write(data);
        }
    }

    internal HttpResponseMessage Respond(HttpRequestMessage request)
    {
        string url = request.RequestUri!.ToString();
        string name = url.Split('/')[^2];
        Asked.Add(name);
        if (Before?.Invoke(name) is { } other) return other;
        byte[] all = _archives[url];
        int from = (int)(request.Headers.Range?.Ranges.Single().From ?? 0);
        var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(all[from..]) };
        if (from > 0) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, all.Length - 1, all.Length);
        return response;
    }

    public void Dispose()
    {
        Http.Dispose();
        Dir.Dispose();
    }
}

/// <summary>Reports at once, on the reporting thread.</summary>
internal sealed class ListProgress<T> : IProgress<T>
{
    public List<T> Reports { get; } = [];

    public void Report(T value) => Reports.Add(value);
}
