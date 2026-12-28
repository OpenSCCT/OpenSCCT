using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using OpenScct.Master;
using OpenScct.Master.Web;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

public sealed class HelpPageTests
{
    private sealed class EmptyReleaseFeed : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") });
        }
    }

    [Fact]
    public async Task HelpPagesAreGoneAndPublishedScreenshotsStay()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string directory = Path.Combine(Path.GetTempPath(), "openscct-help-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            using var handler = new EmptyReleaseFeed();
            using var upstream = new HttpClient(handler);
            var releases = new ReleaseChangelog(upstream);
            MasterOptions options = MasterTests.LocalOptions("private-invite-canary");
            options.Introducer = options.Relay = options.Probe = false;
            options.DataDirectory = directory;
            options.Database = Path.Combine(directory, "accounts.db");
            options.TicketKeyFile = Path.Combine(directory, "tickets.pem");
            options.Discord.ClientId = "fixture-client";
            options.Discord.ClientSecret = "private-secret-canary";
            await using MasterHost master = await MasterHost.StartAsync(options, releases, ct);
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(master.HttpAddress) };
            http.DefaultRequestHeaders.Add("User-Agent", "private-browser-canary");
            foreach (string route in new[] { "/", "/download", "/changelog", "/improvements", "/wiki", "/wiki/game", "/wiki/editor", "/wiki/contributing", "/sitemap.xml" })
            {
                string page = await http.GetStringAsync(route, ct);
                Assert.DoesNotContain("/help", page, StringComparison.Ordinal);
                Assert.DoesNotContain("template=feature_request.yml", page, StringComparison.Ordinal);
            }
            await CheckRetiredReportRoutes(http, directory, ct);
            await CheckShowcaseImages(http, ct);
            var signedInPage = Assert.IsType<ContentHttpResult>(WebHtml.Page(new DefaultHttpContext(), "Wiki", "wiki",
                "<h1>Wiki</h1>", name: "<Fixture player>", csrf: "fixture-csrf", isAdmin: true));
            Assert.Contains("href=\"/wiki\" aria-current=\"page\"", signedInPage.ResponseContent!, StringComparison.Ordinal);
            Assert.Contains("&lt;Fixture player&gt;", signedInPage.ResponseContent!, StringComparison.Ordinal);
            Assert.Contains("action=\"/account/logout\"", signedInPage.ResponseContent!, StringComparison.Ordinal);
            Assert.Contains("href=\"/admin\"", signedInPage.ResponseContent!, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ReceiptCleanupOnlyExpiresOldRowsInExistingDatabases()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        try
        {
            using var store = AccountStore.Open(path);
            using var db = new SqliteConnection($"Data Source={path};Pooling=False");
            db.Open();
            using var sql = db.CreateCommand();

            store.PruneLegacyReportReceipts();
            sql.CommandText = "SELECT name FROM sqlite_schema WHERE name = 'website_bug_reports';";
            Assert.Null(sql.ExecuteScalar());

            sql.CommandText = """
                CREATE TABLE website_bug_reports (id TEXT PRIMARY KEY, created INTEGER NOT NULL);
                INSERT INTO website_bug_reports VALUES ('old', $now - 31 * 86400), ('recent', $now - 29 * 86400);
                """;
            sql.Parameters.AddWithValue("$now", store.Now);
            sql.ExecuteNonQuery();
            store.PruneLegacyReportReceipts();
            sql.CommandText = "SELECT group_concat(id) FROM website_bug_reports;";
            Assert.Equal("recent", sql.ExecuteScalar());
        }
        finally { File.Delete(path); }
    }

    private static async Task CheckRetiredReportRoutes(HttpClient http, string directory, CancellationToken ct)
    {
        foreach (string route in new[] { "/help", "/help/report-bug", "/help/report-bug?area=game&capture=old-id", "/help/report-bug/sent/old-id" })
        {
            using HttpResponseMessage gone = await http.GetAsync(route, ct);
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        }
        foreach (string route in new[] { "capture", "review", "edit", "submit" })
        {
            using HttpResponseMessage result = await http.PostAsync("/help/report-bug/" + route, null, ct);
            Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
        }

        // Public GitHub issues still embed screenshots published before the submission form was retired.
        byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAIAAAB7QOjdAAAAD0lEQVR4nGP4z8DA8J8BAAf/Af8Bf4mnAAAAAElFTkSuQmCC");
        string id = Convert.ToHexStringLower(SHA256.HashData(png));
        Directory.CreateDirectory(Path.Combine(directory, "report-screenshots"));
        await File.WriteAllBytesAsync(Path.Combine(directory, "report-screenshots", id + ".png"), png, ct);
        using HttpResponseMessage image = await http.GetAsync("/help/report-screenshots/" + id + ".png", ct);
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);
        Assert.Equal(png, await image.Content.ReadAsByteArrayAsync(ct));
    }

    private static async Task CheckShowcaseImages(HttpClient http, CancellationToken ct, [CallerFilePath] string sourceFile = "")
    {
        string images = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(sourceFile)!, "../../../docs/images/website"));
        string improvements = await http.GetStringAsync("/improvements", ct);
        string home = await http.GetStringAsync("/", ct);
        Assert.Contains("showcase-editor.webp", improvements, StringComparison.Ordinal);
        Assert.Contains("showcase-scoreboard.webp", improvements, StringComparison.Ordinal);
        var files = Regex.Matches(improvements + home, "src=\"/web/assets/(showcase-[a-z-]+\\.(?:png|webp))\\?v=[a-f0-9]{16}\"")
            .Select(match => match.Groups[1].Value).Distinct();
        foreach (string file in files)
        {
            byte[] source = await File.ReadAllBytesAsync(Path.Combine(images, file), ct);
            string hash = Convert.ToHexStringLower(SHA256.HashData(source));
            string url = "/web/assets/" + file + "?v=" + hash[..16];
            Assert.Contains(url, improvements + home, StringComparison.Ordinal);
            using HttpResponseMessage response = await http.GetAsync(url, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(file.EndsWith(".webp", StringComparison.Ordinal) ? "image/webp" : "image/png", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(hash, Convert.ToHexStringLower(SHA256.HashData(await response.Content.ReadAsByteArrayAsync(ct))));
        }
    }
}
