using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.GitHub;
using OpenScct.Maps;

namespace OpenScct.Launcher.Linux;

/// <summary>Stands in for GitHub: one game release, the map list and a small map. Nothing leaves this PC.</summary>
internal sealed class FixtureServer : HttpMessageHandler
{
    private readonly byte[] _game = Zip(("OpenSCCT.x86_64", "fixture game executable"));
    private readonly byte[] _map = MapZip();
    private readonly Dictionary<string, byte[]> _packs = new[] { "core", "chars", "audio" }
        .ToDictionary(id => id, id => Zip((id + ".txt", "verified fixture " + id)));
    public string Version { get; set; } = "1.0.0";
    public bool Offline { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (Offline) throw new HttpRequestException("Offline smoke fixture");
        string url = request.RequestUri!.AbsoluteUri;
        if (url == ContentStore.IndexUrl)
        {
            var review = new { kind = "community-authored", credits = "Fixture", license = "CC0-1.0",
                evidence = "https://example.test/fixture-provenance", fullSha256 = Hash(_map), simSha256 = Hash(_map) };
            string index = JsonSerializer.Serialize(new
            {
                format = "openscct.content", formatVersion = 1, svmapFormat = "1.0",
                shared = _packs.Select(p => new
                {
                    id = p.Key, title = p.Key, version = "1", contents = new[] { p.Key + ".txt" },
                    download = new { url = "https://fixture.invalid/pack/" + p.Key, size = p.Value.Length, sha256 = Hash(p.Value) },
                }),
                maps = new[] { (Code: "AQU03", Category: "stock"), (Code: "SmokeExtra", Category: "community"), (Code: "Unreviewed", Category: "community") }.Select(map => new
                {
                    id = map.Category + "/" + map.Code, code = map.Code, category = map.Category, title = map.Code,
                    version = "1", modes = new[] { "Deathmatch" }, contentHash = Hash(_map),
                    distribution = map.Code == "Unreviewed" ? null : review,
                    full = new { url = "https://fixture.invalid/map", size = _map.Length, sha256 = Hash(_map) },
                }),
            });
            return Task.FromResult(Text(index));
        }
        if (request.RequestUri.AbsolutePath.EndsWith("/releases", StringComparison.Ordinal))
        {
            var release = new ReleaseInfo
            {
                TagName = "v" + Version, Name = "Fixture " + Version,
                Assets =
                [
                    new ReleaseAsset { Id = 1, Name = "OpenSCCT-" + Version + "-linux-x64.zip", Size = _game.Length, BrowserDownloadUrl = "https://fixture.invalid/game" },
                    new ReleaseAsset { Id = 2, Name = "checksums.txt", Size = 200, BrowserDownloadUrl = "https://fixture.invalid/sums" },
                ],
            };
            return Task.FromResult(Text(JsonSerializer.Serialize(new[] { release })));
        }
        if (url == "https://fixture.invalid/game") return Task.FromResult(Bytes(_game));
        if (url == "https://fixture.invalid/map") return Task.FromResult(Bytes(_map));
        if (url == "https://fixture.invalid/sums") return Task.FromResult(Text(Hash(_game) + "  OpenSCCT-" + Version + "-linux-x64.zip\n"));

        throw new InvalidOperationException("Unexpected smoke HTTP request: " + url);
    }

    private static HttpResponseMessage Text(string value) => new(HttpStatusCode.OK) { Content = new StringContent(value) };
    private static HttpResponseMessage Bytes(byte[] value) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(value) };
    private static string Hash(byte[] value) => Convert.ToHexStringLower(SHA256.HashData(value));
    private static byte[] Zip(params (string Name, string Contents)[] files)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            foreach (var file in files)
            {
                using var entry = zip.CreateEntry(file.Name).Open();
                entry.Write(Encoding.UTF8.GetBytes(file.Contents.ReplaceLineEndings("\n")));
            }
        }
        return buffer.ToArray();
    }

    private static byte[] MapZip()
    {
        byte[] data = Encoding.UTF8.GetBytes("fixture render geometry");
        byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(new
        {
            files = new Dictionary<string, object> { ["render/fixture.bin"] = new { size = data.Length, sha256 = Hash(data) } },
        });
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            using (Stream entry = zip.CreateEntry("manifest.json").Open()) entry.Write(manifest);
            using (Stream entry = zip.CreateEntry("render/fixture.bin").Open()) entry.Write(data);
        }
        return buffer.ToArray();
    }
}
