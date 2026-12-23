using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace OpenScct.Master.Web;

/// <summary>What search engines and link previews read about a page. Without a canonical address it is not indexed.</summary>
internal sealed record PageMeta(string Description, string? Canonical, string Image, string? StructuredData);

/// <summary>Shared presentation primitives and static resources. This class performs no authorization.</summary>
internal static class WebHtml
{
    public const string DefaultWelcome = "OpenSCCT is an open-source rewrite of the Spies vs. Mercenaries multiplayer mode from Splinter Cell: Chaos Theory, with online matches and offline bots.";
    public const string Wordmark = "<span class=\"wordmark\"><span class=\"wordmark-open\">Open</span><span class=\"wordmark-scct\">SCCT</span></span>";

    public static string H(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
    public static string U(string value) => Uri.EscapeDataString(value);
    /// <summary>Content-addressed URLs refresh cached resources even when a preview rebuild uses the same commit.</summary>
    public static string AssetUrl(string path) => AssetVersions.TryGetValue(path, out string? version) ? path + "?v=" + version : path;
    public static string N(long value) => value.ToString("N0", CultureInfo.InvariantCulture);
    public static string Link(string url, string text, string? css = null) =>
        $"<a href=\"{H(url)}\"{(css is null ? "" : " class=\"" + H(css) + "\"")}>{H(text)}</a>";
    public static string Badge(string text, string css = "") => $"<span class=\"badge {H(css)}\">{H(text)}</span>";
    public static string Time(long time) => $"<time datetime=\"{DateTimeOffset.FromUnixTimeSeconds(time):O}\">{H(AccountStore.Format(time))}</time>";
    public static string Duration(int seconds) => seconds <= 0 ? "—" : seconds >= 3600 ? $"{seconds / 3600}h {seconds % 3600 / 60}m" : $"{seconds / 60}m {seconds % 60}s";

    public static void Secure(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; " +
            "frame-ancestors 'none'; form-action 'self'; base-uri 'none'; object-src 'none'";
        context.Response.Headers["X-Frame-Options"] = "DENY";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "same-origin";
    }

    public static IResult Page(HttpContext context, string title, string active, string body, string? name = null, string? csrf = null,
        string? notice = null, bool bad = false, int status = 200, bool isAdmin = false, bool editorTheme = false, PageMeta? meta = null)
    {
        Secure(context);
        string fullTitle = title.Contains("OpenSCCT", StringComparison.Ordinal) ? title : title + " · OpenSCCT";
        string mark = AssetUrl(editorTheme ? "/web/assets/mark-editor.svg" : "/web/assets/mark.svg");
        var html = new StringBuilder("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        html.Append("<meta name=\"color-scheme\" content=\"dark\"><title>").Append(H(fullTitle)).Append("</title>")
            .Append($"<link rel=\"icon\" href=\"{H(mark)}\" type=\"image/svg+xml\"><link rel=\"stylesheet\" href=\"{H(AssetUrl("/web/assets/site.css"))}\">")
            .Append($"<script src=\"{H(AssetUrl("/web/assets/site.js"))}\" defer></script>");
        if (active is "community" or "leaderboards" or "help" or "improvements")
            html.Append($"<link rel=\"stylesheet\" href=\"{H(AssetUrl("/web/assets/community.css"))}\">");
        if (active is "home" or "projects" or "mods" or "progress" or "tools" or "legal" or "search" or "download")
            html.Append($"<link rel=\"stylesheet\" href=\"{H(AssetUrl("/web/assets/projects.css"))}\">");
        if (active == "mods") html.Append($"<link rel=\"stylesheet\" href=\"{H(AssetUrl("/web/assets/mods.css"))}\">");
        if (active == "wiki") html.Append($"<link rel=\"stylesheet\" href=\"{H(AssetUrl("/web/assets/wiki.css"))}\">");
        if (meta is not null) AppendMeta(html, fullTitle, meta);
        html.Append("</head><body class=\"player-site").Append(editorTheme ? " editor-theme" : active == "home" ? " project-home" : active == "download" ? " project-download" : "").Append("\"><a class=\"skip-link\" href=\"#main\">Skip to content</a>")
            .Append($"<header class=\"site-header\"><div class=\"header-inner\"><a class=\"site-brand\" href=\"{(editorTheme ? "/wiki/editor" : "/")}\"><img src=\"{H(mark)}\" alt=\"\" width=\"36\" height=\"36\"><span class=\"brand-copy\">{Wordmark}<small>{(editorTheme ? "MAP EDITOR" : "CHAOS THEORY PROJECTS")}</small></span></a>")
            .Append(active == "home" ? "<form class=\"home-search\" method=\"get\" action=\"/search\" role=\"search\"><label class=\"sr-only\" for=\"home-query\">Search OpenSCCT</label><input id=\"home-query\" role=\"combobox\" aria-expanded=\"false\" aria-autocomplete=\"list\" aria-controls=\"home-suggestions\" aria-keyshortcuts=\"/\" autocomplete=\"off\" name=\"q\" type=\"search\" maxlength=\"96\" placeholder=\"Search\"><button type=\"submit\" aria-label=\"Search OpenSCCT\"><svg viewBox=\"0 0 24 24\" width=\"20\" height=\"20\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" aria-hidden=\"true\"><circle cx=\"10\" cy=\"10\" r=\"6\"/><path d=\"m15 15 5 5\"/></svg></button><kbd aria-hidden=\"true\">/</kbd><ul id=\"home-suggestions\" role=\"listbox\" class=\"home-suggestions\" aria-label=\"Search suggestions\" hidden></ul></form>" : "")
            .Append("<button class=\"menu-toggle button secondary\" type=\"button\" aria-expanded=\"false\" aria-controls=\"primary-navigation\">Menu</button><nav id=\"primary-navigation\" class=\"primary-nav\" aria-label=\"Main navigation\">");
        foreach ((string url, string label, string key) in new[] { ("/", "Projects", "home"), ("/progress", "Progress", "progress"),
            ("/mods", "Mods", "mods"), ("/tools", "Tools", "tools"), ("/community", "Player hub", "community"),
            ("/wiki", "Wiki", "wiki"), ("/changelog", "Updates", "changelog"), ("/help", "Help", "help") })
            html.Append("<a href=\"").Append(url).Append('"').Append(active == key ? " aria-current=\"page\"" : "").Append('>').Append(label).Append("</a>");
        html.Append("</nav><div class=\"header-actions\">").Append(active == "home" ? "<a class=\"hub-nav-projects\" href=\"/#editions\">Projects</a><a class=\"hub-nav-progress\" href=\"/progress\">Progress</a><a class=\"home-mods\" href=\"/mods\">Mods</a>" : "").Append(Link("/download", "Download", "button compact header-download"));
        html.Append(name is not null ? "<a href=\"/account\" class=\"account-link\" aria-label=\"" + H("My account: " + name) + "\">" + H(name) + "</a>" : Link("/account", "Sign in", "account-link"));
        if (isAdmin && name is not null) html.Append(Link("/admin", "Admin", "button secondary compact header-admin"));
        if (name is not null && !string.IsNullOrEmpty(csrf))
            html.Append("<form class=\"header-signout\" method=\"post\" action=\"/account/logout\">").Append(Csrf(csrf))
                .Append("<button class=\"button secondary compact\" type=\"submit\" aria-label=\"Sign out of this browser\">Sign out</button></form>");
        html.Append("</div></div></header><main id=\"main\" class=\"site-main\">");
        if (!string.IsNullOrEmpty(notice)) html.Append("<div role=\"status\" class=\"notice ").Append(bad ? "bad" : "ok").Append("\">").Append(H(notice)).Append("</div>");
        if (active == "improvements") body += "<p class=\"help-context\">Have an idea or found a problem? " + Link("/help", "Help improve OpenSCCT →", "text-link") + "</p>";
        html.Append(body).Append("</main><footer class=\"site-footer\"><div><span class=\"footer-brand\">").Append(Wordmark).Append("</span><p>")
            .Append(editorTheme ? "Map creation for OpenSCCT." : "Splinter Cell: Chaos Theory community projects.").Append("</p></div>")
            .Append("<nav aria-label=\"Footer\"><a href=\"/download\">Download</a><a href=\"/wiki\">Wiki</a><a href=\"/improvements\">Improvements</a><a href=\"/changelog\">Updates</a><a href=\"/help\">Help &amp; feedback</a><a href=\"https://github.com/OpenSCCT/OpenSCCT\">Source code</a>")
            .Append("<a href=\"/legal\">Legal</a><a href=\"https://github.com/OpenSCCT/OpenSCCT/blob/main/docs/legal/PRIVACY.md\">Privacy</a><a href=\"https://github.com/OpenSCCT/OpenSCCT/blob/main/docs/legal/TERMS.md\">Terms</a></nav>")
            .Append("<small>Community project. Not affiliated with Ubisoft.</small></footer></body></html>");
        return Results.Content(html.ToString(), "text/html; charset=utf-8", Encoding.UTF8, status);
    }

    private static void AppendMeta(StringBuilder html, string title, PageMeta meta)
    {
        void Tag(string kind, string name, string value) =>
            html.Append("<meta ").Append(kind).Append("=\"").Append(name).Append("\" content=\"").Append(H(value)).Append("\">");
        Tag("name", "description", meta.Description);
        if (meta.Canonical is null) Tag("name", "robots", "noindex, follow");
        else
        {
            html.Append("<link rel=\"canonical\" href=\"").Append(H(meta.Canonical)).Append("\">");
            Tag("name", "robots", "max-image-preview:large");
            Tag("property", "og:url", meta.Canonical);
        }
        Tag("property", "og:type", "website");
        Tag("property", "og:site_name", "OpenSCCT");
        Tag("property", "og:title", title);
        Tag("property", "og:description", meta.Description);
        Tag("property", "og:image", meta.Image);
        Tag("name", "twitter:card", "summary_large_image");
        // A data block never runs, so the script policy does not apply. The JSON encoder escapes "<".
        if (meta.StructuredData is not null) html.Append("<script type=\"application/ld+json\">").Append(meta.StructuredData).Append("</script>");
    }

    public static string PageHeader(string eyebrow, string title, string description, string action = "") =>
        $"<div class=\"page-heading\"><div><p class=\"eyebrow\">{H(eyebrow)}</p><h1>{H(title)}</h1><p class=\"lead\">{H(description)}</p></div>{action}</div>";
    public static string Section(string title, string content, string extra = "") =>
        $"<section class=\"section\"><div class=\"section-heading\"><h2>{H(title)}</h2>{extra}</div>{content}</section>";
    public static string Empty(string title, string description) => $"<div class=\"empty-state\"><span class=\"empty-mark\" aria-hidden=\"true\">○</span><h3>{H(title)}</h3><p>{H(description)}</p></div>";
    public static string Stat(string label, string value, string note = "") =>
        $"<div class=\"stat-card\"><span>{H(label)}</span><strong>{H(value)}</strong><small>{H(note)}</small></div>";
    public static string Table(string[] headers, IEnumerable<string[]> rows, string empty = "Nothing to show yet.")
    {
        var html = new StringBuilder("<div class=\"table-wrap\"><table><thead><tr>");
        foreach (string heading in headers) html.Append("<th scope=\"col\">").Append(H(heading)).Append("</th>");
        html.Append("</tr></thead><tbody>");
        int count = 0;
        foreach (string[] row in rows)
        {
            html.Append("<tr>");
            foreach (string cell in row) html.Append("<td>").Append(cell).Append("</td>");
            html.Append("</tr>");
            count++;
        }
        if (count == 0) html.Append("<tr><td class=\"table-empty\" colspan=\"").Append(headers.Length).Append("\">").Append(H(empty)).Append("</td></tr>");
        return html.Append("</tbody></table></div>").ToString();
    }
    public static string Pager(string url, int page, bool more)
    {
        if (page == 0 && !more) return string.Empty;
        string join = url.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        return "<nav class=\"pagination\" aria-label=\"Pagination\">" + (page > 0 ? Link(url + join + "page=" + (page - 1).ToString(CultureInfo.InvariantCulture), "← Previous", "button secondary compact") : "<span></span>") +
            $"<span>Page {page + 1}</span>" + (more ? Link(url + join + "page=" + (page + 1).ToString(CultureInfo.InvariantCulture), "Next →", "button secondary compact") : "<span></span>") + "</nav>";
    }
    public static string Hidden(string name, string value) => $"<input type=\"hidden\" name=\"{H(name)}\" value=\"{H(value)}\">";
    public static string Csrf(string csrf) => Hidden("csrf", csrf);
    public static string LiveStatus => "<div class=\"live-status\" role=\"status\"><span class=\"status-dot\"></span><span data-live-status>Live · updates every 30 seconds</span></div>";

    private static readonly Dictionary<string, (byte[] Bytes, string Type)> Assets = LoadAssets();
    private static readonly Dictionary<string, string> AssetVersions = LoadAssetVersions();

    private static Dictionary<string, string> LoadAssetVersions()
    {
        var versions = new Dictionary<string, string>(StringComparer.Ordinal);
        Assembly assembly = typeof(WebHtml).Assembly;
        foreach (string name in assembly.GetManifestResourceNames())
        {
            int separator = name.IndexOf('/');
            if (separator < 0 || name[..separator] is not ("web" or "admin")) continue;
            using Stream? stream = assembly.GetManifestResourceStream(name);
            if (stream is null) continue;
            versions["/" + name[..separator] + "/assets/" + name[(separator + 1)..]] = Convert.ToHexStringLower(SHA256.HashData(stream))[..16];
        }
        return versions;
    }
    private static Dictionary<string, (byte[], string)> LoadAssets()
    {
        var assets = new Dictionary<string, (byte[], string)>(StringComparer.Ordinal);
        Assembly assembly = typeof(WebHtml).Assembly;
        foreach (string name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("web/", StringComparison.Ordinal)))
        {
            using Stream? stream = assembly.GetManifestResourceStream(name);
            if (stream is null) continue;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            string file = name[4..];
            string type = Path.GetExtension(file) switch { ".css" => "text/css; charset=utf-8", ".js" => "text/javascript; charset=utf-8", ".svg" => "image/svg+xml", ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp", ".woff2" => "font/woff2", _ => "application/octet-stream" };
            assets[file] = (copy.ToArray(), type);
        }
        return assets;
    }
    public static void MapAssets(WebApplication app) => app.MapGet("/web/assets/{file}", (HttpContext c, string file) =>
    {
        if (!Assets.TryGetValue(file, out var asset)) return Results.NotFound();
        // A versioned address names these exact bytes, so it never needs to be fetched again.
        bool versioned = AssetVersions.TryGetValue("/web/assets/" + file, out string? version) && c.Request.Query["v"] == version;
        c.Response.Headers.CacheControl = versioned ? "public, max-age=31536000, immutable" : "public, max-age=300";
        c.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Results.Bytes(asset.Bytes, asset.Type);
    });
}
