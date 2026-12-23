using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using OpenScct.Master;
using OpenScct.Master.Player;
using OpenScct.Master.Web;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

public sealed class WebsiteNavigationTests
{
    private sealed class EmptyReleases : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") });
    }

    private sealed class ReportFeed(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            return Task.FromResult(respond());
        }
    }

    [Fact]
    public async Task ProgressReportsFollowTheFeedAndKeepItAcrossRestarts()
    {
        string directory = Directory.CreateTempSubdirectory("openscct-progress-feed-").FullName;
        try
        {
            string sidecar = Path.Combine(directory, "project-progress.json");
            using var stream = typeof(MasterHost).Assembly.GetManifestResourceStream("project-progress.json")!;
            JsonNode report = JsonNode.Parse(stream)!;
            JsonNode target = report["editions"]!.AsArray().Single(e => e!["id"]!.GetValue<string>() == "pc")!["targets"]![0]!;
            target["label"] = "Feed checkpoint";
            target["matched_bytes"] = 731;
            target["matched_units"] = 1;
            string served = report.ToJsonString();
            File.WriteAllText(sidecar, served.Replace("Feed checkpoint", "Stale sidecar", StringComparison.Ordinal));

            HttpStatusCode status = HttpStatusCode.OK;
            using var feed = new ReportFeed(() => new HttpResponseMessage(status) { Content = new StringContent(served) });
            using var client = new HttpClient(feed);
            static string Label(ProjectProgressReport source) => source.ReadEditions().EnumerateArray()
                .Single(e => e.GetProperty("id").GetString() == "pc").GetProperty("targets")[0].GetProperty("label").GetString()!;
            Assert.Equal("Stale sidecar", Label(new ProjectProgressReport(sidecar)));

            // Refresh before the first page, so no background refresh races the assertions below.
            var progress = new ProjectProgressReport(sidecar, "https://feed.invalid/progress.json", client);
            await progress.RefreshAsync();
            Assert.Equal("Feed checkpoint", Label(progress));
            Assert.Equal(served, File.ReadAllText(sidecar));

            // A failed or malformed fetch keeps the last good report.
            status = HttpStatusCode.BadGateway;
            await progress.RefreshAsync();
            served = "{\"schema_version\":1,\"editions\":[]}";
            status = HttpStatusCode.OK;
            await progress.RefreshAsync();
            Assert.Equal("Feed checkpoint", Label(progress));

            // A restarted master without a reachable feed serves the persisted copy.
            Assert.Equal("Feed checkpoint", Label(new ProjectProgressReport(sidecar)));
            Assert.Equal(3, feed.Requests);

            // Once started it fetches without a visitor, so the first page already shows the new numbers.
            served = report.ToJsonString().Replace("Feed checkpoint", "Polled checkpoint", StringComparison.Ordinal);
            using var polled = new ProjectProgressReport(sidecar, "https://feed.invalid/progress.json", client);
            Assert.Null(polled.Checked);
            polled.Start();
            for (int i = 0; i < 200 && polled.Checked is null; i++) await Task.Delay(25, TestContext.Current.CancellationToken);
            Assert.NotNull(polled.Checked);
            Assert.Equal("Polled checkpoint", Label(polled));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ProgressReportsReloadAtomicallyAndRetainTheLastGoodCheckpoint()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string directory = Directory.CreateTempSubdirectory("openscct-progress-").FullName;
        try
        {
            using var feed = new HttpClient(new EmptyReleases());
            MasterOptions options = MasterTests.LocalOptions("progress-fixture");
            options.Introducer = options.Relay = options.Probe = false;
            options.DataDirectory = directory;
            options.Database = "accounts.db";
            options.TicketKeyFile = "tickets.pem";
            options.Discord.ClientId = "fixture-client";
            options.Discord.ClientSecret = "fixture-secret";
            await using MasterHost master = await MasterHost.StartAsync(options, new ReleaseChangelog(feed), ct);
            using var http = new HttpClient { BaseAddress = new Uri(master.HttpAddress) };
            const string label = "Synthetic Steam checkpoint";
            string sidecar = options.ResolvePath("project-progress.json");
            Assert.DoesNotContain(label, await http.GetStringAsync("/progress", ct), StringComparison.Ordinal);
            using var stream = typeof(MasterHost).Assembly.GetManifestResourceStream("project-progress.json")!;
            JsonNode report = JsonNode.Parse(stream)!;
            JsonNode target = report["editions"]!.AsArray().Single(e => e!["id"]!.GetValue<string>() == "pc")!["targets"]![0]!;
            target["label"] = label;
            target["matched_bytes"] = 731;
            target["matched_units"] = 1;
            target["total_bytes"] = 8_000_000;
            target["candidate_bytes"] = 4_000_000;
            target["candidate_units"] = 2;
            void Replace(string data)
            {
                File.WriteAllText(sidecar + ".new", data);
                File.Move(sidecar + ".new", sidecar, overwrite: true);
            }
            Replace(report.ToJsonString());
            Assert.Contains(label, await http.GetStringAsync("/progress", ct), StringComparison.Ordinal);
            Assert.Contains("731 / ", await http.GetStringAsync("/progress", ct), StringComparison.Ordinal);
            // The headline is confirmed code alone, the same figure as the project's README.
            string page = await http.GetStringAsync("/progress", ct);
            Assert.Contains("<strong>&lt;0.01%</strong> matched", page, StringComparison.Ordinal);
            Assert.Contains("Another 50.00% matches too.", page, StringComparison.Ordinal);
            target["matched_bytes"] = 732;
            Replace(report.ToJsonString());
            Assert.Contains("732 / ", await http.GetStringAsync("/progress", ct), StringComparison.Ordinal);
            // Three 16 KB squares, the last one partly filled: it is done only when every byte is.
            foreach ((int matched, int candidates, int[] squares) in new (int, int, int[])[]
                { (39_999, 0, [1, 0, 2]), (40_000, 0, [0, 0, 3]), (20_000, 19_999, [1, 1, 1]), (20_000, 20_000, [0, 2, 1]) })
            {
                target["total_bytes"] = 40_000;
                target["matched_bytes"] = matched;
                target["candidate_bytes"] = candidates;
                target["candidate_units"] = Math.Min(candidates, 2);
                Replace(report.ToJsonString());
                Match grid = Regex.Match(await http.GetStringAsync("/progress", ct),
                    "aria-label=\"" + label + ":[^>]*>\\s*<path class=\"grid-left\" d=\"([^\"]*)\"/><path class=\"grid-unconfirmed\" d=\"([^\"]*)\"/><path class=\"grid-matched\" d=\"([^\"]*)\"/>");
                Assert.True(grid.Success);
                Assert.Equal(squares, grid.Groups.Values.Skip(1).Select(g => g.Value.Count(c => c == 'M')));
            }
            // The home page shows each program's share. A program without a measured total has none.
            target["matched_bytes"] = 10_001;
            Replace(report.ToJsonString());
            Assert.Contains("<strong>25.00%</strong> <span>of the " + label + " code matched</span>", await http.GetStringAsync("/", ct), StringComparison.Ordinal);
            target["total_bytes"] = null;
            Replace(report.ToJsonString());
            Assert.DoesNotContain(label, await http.GetStringAsync("/", ct), StringComparison.Ordinal);
            target["total_bytes"] = 8_000_000;
            target["matched_bytes"] = 732;
            target["candidate_bytes"] = 4_000_000;
            target["candidate_units"] = 2;
            Replace(report.ToJsonString());
            Assert.Contains("732 / ", await http.GetStringAsync("/progress", ct), StringComparison.Ordinal);
            target["matched_bytes"] = 733;
            target.AsObject().Remove("candidate_units");
            foreach (string invalid in new[] { "{", "{}", """{"schema_version":1,"editions":[]}""", report.ToJsonString() })
            {
                Replace(invalid);
                Assert.Contains("732 / ", await http.GetStringAsync("/progress", ct), StringComparison.Ordinal);
            }
            File.Delete(sidecar);
            Assert.Contains(label, await http.GetStringAsync("/progress", ct), StringComparison.Ordinal);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task SearchEnginesGetASitemapDistinctPageMetadataAndCompressedPages()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string directory = Directory.CreateTempSubdirectory("openscct-seo-").FullName;
        try
        {
            using var feed = new HttpClient(new EmptyReleases());
            MasterOptions options = MasterTests.LocalOptions("seo-fixture");
            options.Introducer = options.Relay = options.Probe = false;
            options.DataDirectory = directory;
            options.Database = "accounts.db";
            options.TicketKeyFile = "tickets.pem";
            options.PublicUrl = "https://site.example";
            options.Discord.ClientId = "fixture-client";
            options.Discord.ClientSecret = "fixture-secret";
            await using MasterHost master = await MasterHost.StartAsync(options, new ReleaseChangelog(feed), ct);
            using var http = new HttpClient { BaseAddress = new Uri(master.HttpAddress) };

            string robots = await http.GetStringAsync("/robots.txt", ct);
            Assert.Contains("Sitemap: https://site.example/sitemap.xml", robots, StringComparison.Ordinal);
            XDocument sitemap = XDocument.Parse(await http.GetStringAsync("/sitemap.xml", ct));
            string[] pages = sitemap.Descendants().Where(e => e.Name.LocalName == "loc").Select(e => e.Value).ToArray();
            Assert.Equal(pages.Length, pages.Distinct(StringComparer.Ordinal).Count());
            foreach (WikiContent.Article article in WikiContent.Articles)
                Assert.Contains("https://site.example/wiki/" + article.Slug, pages);

            var titles = new HashSet<string>(StringComparer.Ordinal);
            var descriptions = new HashSet<string>(StringComparer.Ordinal);
            foreach (string page in pages)
            {
                string html = await http.GetStringAsync(page["https://site.example".Length..], ct);
                Assert.Contains("<link rel=\"canonical\" href=\"" + page + "\">", html, StringComparison.Ordinal);
                Assert.DoesNotContain("noindex", html, StringComparison.Ordinal);
                Assert.True(titles.Add(Regex.Match(html, "<title>(.+?)</title>").Groups[1].Value), "Repeated title: " + page);
                string description = WebUtility.HtmlDecode(Regex.Match(html, "<meta name=\"description\" content=\"([^\"]+)\">").Groups[1].Value);
                Assert.True(descriptions.Add(description), "Repeated description: " + page);
                Assert.InRange(description.Length, 20, 170);
                Assert.Single(Regex.Matches(html, "<h1[ >]"));
                string image = Regex.Match(html, "<meta property=\"og:image\" content=\"https://site\\.example([^\"]+)\">").Groups[1].Value;
                using HttpResponseMessage preview = await http.GetAsync(image, ct);
                Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
                Assert.Contains("immutable", preview.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
                foreach (Match data in Regex.Matches(html, "<script type=\"application/ld\\+json\">(.+?)</script>"))
                    Assert.Equal("https://schema.org", JsonNode.Parse(data.Groups[1].Value)!["@context"]!.GetValue<string>());
            }

            // Filters and tracking parameters belong to the plain page. Searches, later pages and private pages stay out.
            foreach (string variant in new[] { "/mods?edition=godot", "/mods?utm_source=x", "/Mods/" })
                Assert.Contains("<link rel=\"canonical\" href=\"https://site.example/mods\">", await http.GetStringAsync(variant, ct), StringComparison.Ordinal);
            foreach (string variant in new[] { "/mods?q=bank", "/search", "/players?page=2", "/account" })
            {
                string html = await http.GetStringAsync(variant, ct);
                Assert.Contains("content=\"noindex, follow\"", html, StringComparison.Ordinal);
                Assert.DoesNotContain("rel=\"canonical\"", html, StringComparison.Ordinal);
            }

            using HttpResponseMessage head = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/"), ct);
            Assert.Equal(HttpStatusCode.OK, head.StatusCode);

            // A signed-in page carries a form token, so it is never compressed.
            async Task<bool> Compressed(string path, string? cookie = null)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                request.Headers.Add("Accept-Encoding", "br");
                if (cookie is not null) request.Headers.Add("Cookie", cookie);
                using HttpResponseMessage response = await http.SendAsync(request, ct);
                return response.Content.Headers.ContentEncoding.Contains("br");
            }
            Assert.True(await Compressed("/mods"));
            Assert.True(await Compressed("/web/assets/site.css"));
            Assert.True(await Compressed("/web/assets/site.css", "svm_player=token"));
            Assert.False(await Compressed("/mods", "svm_player=token"));
            Assert.False(await Compressed("/account"));
            Assert.False(await Compressed("/api/v1/status"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task PublicPagesLinkToWorkingWikiArticlesAndVersionedAssets()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string directory = Path.Combine(Path.GetTempPath(), "openscct-website-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            using var feed = new HttpClient(new EmptyReleases());
            MasterOptions options = MasterTests.LocalOptions("website-fixture");
            options.Introducer = options.Relay = options.Probe = false;
            options.Database = Path.Combine(directory, "accounts.db");
            options.TicketKeyFile = Path.Combine(directory, "tickets.pem");
            options.Discord.ClientId = "fixture-client";
            options.Discord.ClientSecret = "fixture-secret";
            await using MasterHost master = await MasterHost.StartAsync(options, new ReleaseChangelog(feed), ct);
            using var http = new HttpClient { BaseAddress = new Uri(master.HttpAddress) };
            var guides = new HashSet<string>(StringComparer.Ordinal);
            var assets = new HashSet<string>(StringComparer.Ordinal);
            foreach (string route in new[] { "/", "/community", "/projects/ps2", "/projects/pc", "/projects/godot", "/projects/unreal",
                "/progress", "/mods", "/tools", "/legal", "/projects/ps2/decomp", "/projects/pc/decomp", "/help", "/download", "/improvements", "/leaderboards", "/wiki", "/wiki/game", "/wiki/editor" })
            {
                string html = await http.GetStringAsync(route, ct);
                Assert.Contains("href=\"/wiki\"", html, StringComparison.Ordinal);
                Assert.Contains("href=\"/legal\"", html, StringComparison.Ordinal);
                foreach (Match match in Regex.Matches(html, "(?:href|src)=\"([^\"]+)\""))
                {
                    string target = WebUtility.HtmlDecode(match.Groups[1].Value);
                    if (target.StartsWith("/wiki/", StringComparison.Ordinal)) guides.Add(target);
                    if (target.StartsWith("/web/assets/", StringComparison.Ordinal)) assets.Add(target);
                }
                foreach (Match match in Regex.Matches(html, "href=\"#([^\"]+)\""))
                    Assert.Contains("id=\"" + match.Groups[1].Value + "\"", html, StringComparison.Ordinal);
            }
            Assert.True(guides.Count >= 15, "Public pages should expose gameplay and editor guides.");
            foreach (WikiContent.Article article in WikiContent.Articles)
                Assert.Contains("/wiki/" + article.Slug, guides);
            foreach (string target in guides)
            {
                string[] parts = target.Split('#', 2);
                string html = await http.GetStringAsync(parts[0], ct);
                if (parts.Length == 2) Assert.Contains("id=\"" + parts[1] + "\"", html, StringComparison.Ordinal);
                if (WikiContent.Find(parts[0]["/wiki/".Length..]) is { } article)
                {
                    string mark = article.Category == "editor" ? "mark-editor.svg" : "mark.svg";
                    Assert.Contains("<link rel=\"icon\" href=\"" + WebHtml.AssetUrl("/web/assets/" + mark) + "\"", html, StringComparison.Ordinal);
                    Assert.Equal(article.Category == "editor", html.Contains("class=\"player-site editor-theme\"", StringComparison.Ordinal));
                    Assert.Contains("href=\"/wiki/" + (article.Category == "editor" ? "editor" : "game") + "\"", html, StringComparison.Ordinal);
                }
            }
            foreach (string asset in assets)
            {
                Assert.Matches("\\?v=[a-f0-9]{16}$", asset);
                using HttpResponseMessage response = await http.GetAsync(asset, ct);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.True(response.Content.Headers.ContentLength > 0);
            }
            string home = await http.GetStringAsync("/", ct);
            string progress = await http.GetStringAsync("/progress", ct);
            string mods = await http.GetStringAsync("/mods", ct);
            foreach (string edition in new[] { "godot", "unreal" })
            {
                Assert.Contains("href=\"/projects/" + edition + "\"", home, StringComparison.Ordinal);
                Assert.Contains("id=\"" + edition + "\"", progress, StringComparison.Ordinal);
                Assert.Contains("id=\"" + edition + "\"", mods, StringComparison.Ordinal);
            }
            Assert.Contains("id=\"game-versions\"", home, StringComparison.Ordinal);
            Assert.Contains("OpenSCCT Unreal 5.8.4", home, StringComparison.Ordinal);
            Assert.DoesNotContain("id=\"originals\"", home, StringComparison.Ordinal);
            string godot = await http.GetStringAsync("/projects/godot", ct);
            Assert.Contains("11 match maps", godot, StringComparison.Ordinal);
            Assert.Contains("your installed Steam copy", godot, StringComparison.Ordinal);
            Assert.Contains("optional Enhanced variants", godot, StringComparison.Ordinal);
            foreach (string step in new[] { "Disassemble", "Rewrite", "Verify" })
                Assert.Contains("<h3>" + step + "</h3>", home, StringComparison.Ordinal);
            foreach (string title in new[] { "Unofficial", "No game files", "Your own copy" })
                Assert.Contains("<h3>" + title + "</h3>", home, StringComparison.Ordinal);
            string search = await http.GetStringAsync("/search?q=spimdisasm", ct);
            Assert.Contains("href=\"/tools#decomp-tools\"", search, StringComparison.Ordinal);
            string searchMiss = await http.GetStringAsync("/search?q=%3Cscript%3E", ct);
            Assert.Contains("No results", searchMiss, StringComparison.Ordinal);
            Assert.DoesNotContain("<script>", searchMiss, StringComparison.Ordinal);
            Assert.Contains("Full report and sources", home, StringComparison.Ordinal);
            Assert.Contains("href=\"https://github.com/OpenSCCT/scct-decomp/blob/main/reports/progress.json\"", progress, StringComparison.Ordinal);
            // The matching decompilation and its evidence live in OpenSCCT/scct-decomp, not the hub.
            foreach (string page in new[] { progress, await http.GetStringAsync("/projects/pc", ct), await http.GetStringAsync("/projects/ps2", ct) })
            {
                Assert.DoesNotMatch("github\\.com/OpenSCCT/OpenSCCT/(blob|tree)/main/(decomp|pc|ps2)\\b", page);
                Assert.Contains("https://github.com/OpenSCCT/scct-decomp/", page, StringComparison.Ordinal);
            }
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/projects/unknown", ct)).StatusCode);
            string help = await http.GetStringAsync("/help", ct);
            Assert.Contains("<details>", help, StringComparison.Ordinal);
            Assert.Contains("/wiki/troubleshooting", help, StringComparison.Ordinal);
            Assert.DoesNotContain("/blob/main/docs/README.md", help, StringComparison.Ordinal);
            string invalid = await http.GetStringAsync("/leaderboards?sort=%3Cscript%3E&page=invalid", ct);
            Assert.Contains("<option value=\"xp\" selected>", invalid, StringComparison.Ordinal);
            Assert.DoesNotContain("<script>", invalid, StringComparison.Ordinal);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
