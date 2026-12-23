using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using OpenScct.Master.Web;
using static OpenScct.Master.Web.WebHtml;

namespace OpenScct.Master.Player;

/// <summary>What search engines and link previews read: robots.txt, the sitemap and each page's metadata.</summary>
internal sealed partial class PlayerPortal
{
    private const string PreviewImage = "/web/assets/showcase-hero.webp";

    // Only pages that stand on their own. Single profiles and rounds are left out and marked noindex.
    private static readonly string[] SitemapPages =
    [
        "/", "/download", "/community", "/projects/godot", "/projects/unreal", "/improvements", "/mods", "/progress",
        "/projects/pc/decomp", "/projects/ps2/decomp", "/tools", "/servers", "/leaderboards", "/players", "/matches",
        "/changelog", "/help", "/legal", "/wiki", "/wiki/game", "/wiki/editor",
    ];

    private void MapSeo(WebApplication app)
    {
        Get(app, "/robots.txt", _ => Results.Text(
            "User-agent: *\nDisallow: /admin\nDisallow: /api/\nDisallow: /auth/\nDisallow: /link/\nDisallow: /mods/download/\nDisallow: /search/suggestions\n\n" +
            "Sitemap: " + _options.PublicBaseUrl + "/sitemap.xml\n", "text/plain", Encoding.UTF8));
        Get(app, "/sitemap.xml", _ => Results.Text(Sitemap(), "application/xml", Encoding.UTF8));
    }

    private string Sitemap()
    {
        var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n");
        foreach (string path in SitemapPages.Concat(_communityMaps.Current().Select(MapPage)).Concat(WikiContent.Articles.Select(a => "/wiki/" + a.Slug)))
            xml.Append("  <url><loc>").Append(H(_options.PublicBaseUrl + path)).Append("</loc></url>\n");
        return xml.Append("</urlset>\n").ToString();
    }

    /// <summary>
    /// Filters and tracking parameters share the plain page's address. Search results, later list pages, account pages
    /// and errors stay out of the index.
    /// </summary>
    private PageMeta Meta(HttpContext c, string active, int status, string? description, string? path, bool index, string? image, string? structuredData)
    {
        index = index && status == 200 && active != "account" && PageOf(c) == 0 && string.IsNullOrWhiteSpace(c.Request.Query["q"].ToString());
        path ??= "/" + (c.Request.Path.Value ?? string.Empty).Trim('/').ToLowerInvariant();
        return new(description ?? DefaultWelcome, index ? _options.PublicBaseUrl + path : null,
            _options.PublicBaseUrl + AssetUrl(image ?? PreviewImage), index ? structuredData : null);
    }

    private string SiteData() => JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["@context"] = "https://schema.org", ["@type"] = "WebSite", ["name"] = "OpenSCCT",
        ["alternateName"] = "Open Splinter Cell Chaos Theory", ["url"] = _options.PublicBaseUrl + "/",
    });

    private string BreadcrumbData(params (string Name, string Path)[] trail) => JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["@context"] = "https://schema.org", ["@type"] = "BreadcrumbList",
        ["itemListElement"] = trail.Select((step, i) => new Dictionary<string, object>
        {
            ["@type"] = "ListItem", ["position"] = i + 1, ["name"] = step.Name, ["item"] = _options.PublicBaseUrl + step.Path,
        }).ToArray(),
    });
}
