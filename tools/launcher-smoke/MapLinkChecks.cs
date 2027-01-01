using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.Launch;
using OpenScct.Maps;

internal static class MapLinkChecks
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static void Run(Assembly app, string output)
    {
        using var handler = new Catalogue();
        using var http = new HttpClient(handler);
        string packs = Path.Combine(output, "map-link-" + Guid.NewGuid().ToString("N"));
        Type type = app.GetType("OpenScct.Launcher.App.MapBrowser", true)!;
        bool inUse = false;
        var store = new ContentStore(packs, http);
        using var maps = (Control)Activator.CreateInstance(type, store, new MapQueue(store, Path.Combine(packs, "map-queue.json")), (Func<bool>)(() => inUse), null)!;
        using var form = new Form
        {
            StartPosition = FormStartPosition.Manual, Location = new Point(-24000, -24000), ShowInTaskbar = false, ClientSize = new Size(1000, 700),
        };
        form.Controls.Add(maps);
        T Field<T>(string name) => (T)type.GetField(name, Hidden)!.GetValue(maps)!;
        void Invoke(string name, params object?[] args) => type.GetMethod(name, Hidden)!.Invoke(maps, args);
        void Require(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
        Control grid = Field<Control>("_grid");
        List<string> Codes(string property) => ((System.Collections.IEnumerable)grid.GetType().GetProperty(property, Hidden)!.GetValue(grid)!)
            .Cast<object>().Select(e => (string)e.GetType().GetProperty("Code")!.GetValue(e)!).ToList();
        var search = Field<TextBox>("_search");
        var status = Field<Label>("_status");
        var download = Field<Button>("_download");

        Require(WebMapRequest.TryParse("openscct://maps/testb", out string? cold), "Map URI rejected.");
        Invoke("ReviewMap", cold);
        form.Show();
        Invoke("Open");
        PumpUntil(() => Codes("Selected").Count == 1 && download.Visible);
        Require(Codes("Selected")[0] == "testB", "Cold link selected the wrong map.");
        Require(Codes("Entries").SequenceEqual(["testA", "testB"]), "The stock map is offered as an extra map.");

        search.Text = "Map B";
        Require(Codes("Entries").SequenceEqual(["testB"]), "Search kept a map that does not match.");
        using var lifetime = new CancellationTokenSource();
        string pipe = WebJoinPipe.MapsName + ".Smoke." + Guid.NewGuid().ToString("N");
        Task listener = WebJoinPipe.ListenAsync(code => form.BeginInvoke(() => Invoke("ReviewMap", code)), lifetime.Token, pipe);
        try
        {
            if (!WebJoinPipe.SendAsync(pipe, "testA").GetAwaiter().GetResult()) throw new IOException("Map handoff failed.");
            PumpUntil(() => Codes("Selected") is ["testA"]);
            inUse = true;
            download.PerformClick();
            Require(status.Text.Contains("Close any running OpenSCCT", StringComparison.Ordinal), "Shared content changes are not guarded.");
            inUse = false;
            Invoke("ReviewMap", "Unavailable");
            Require(!download.Visible && Codes("Selected").Count == 0 && status.Text.Contains("unavailable", StringComparison.OrdinalIgnoreCase),
                "Unknown map left an actionable selection.");
            Require(handler.Reads == 1 && !Directory.Exists(Path.Combine(packs, "svmap")), "Reviewing a map attempted installation.");
            Console.WriteLine("Map review passed: cold selection, search, filtered warm IPC handoff, content guard, unknown code, zero installs.");
        }
        finally
        {
            lifetime.Cancel();
            listener.GetAwaiter().GetResult();
            form.Close();
        }
    }

    private static void PumpUntil(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (!done() && clock.Elapsed < TimeSpan.FromSeconds(5))
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
        if (!done()) throw new TimeoutException("Map review did not reach the expected state.");
    }

    private sealed class Catalogue : HttpMessageHandler
    {
        public int Reads { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (request.RequestUri?.AbsoluteUri != ContentStore.IndexUrl) throw new IOException("Unexpected map download.");
            Reads++;
            string hash = new('a', 64);
            object Map(string code, string title) => new
            {
                code, title, modes = new[] { "Story" },
                full = new { url = "https://example.org/map.zip", size = 128, sha256 = hash },
                distribution = new { kind = "community-authored", credits = "Fixture", license = "CC0", evidence = "https://example.org/credits", fullSha256 = hash, simSha256 = hash }
            };
            var catalogue = new { format = ContentIndex.Format, formatVersion = 1,
                maps = new[] { Map("testA", "Map A"), Map("testB", "Map B"), Map(SteamVersusMaps.DefaultHostMap, "Stock") } };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(catalogue)) });
        }
    }
}
