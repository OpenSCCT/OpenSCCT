using OpenScct.Project;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using OpenScct.Master.Web;
using static OpenScct.Master.Web.WebHtml;

namespace OpenScct.Master.Player;

internal sealed partial class PlayerPortal
{
    private const string HubSource = "https://github.com/OpenSCCT/OpenSCCT";
    private const string UnrealSource = "https://github.com/OpenSCCT/OpenSCCT-Unreal";
    private const string EditorSource = "https://github.com/OpenSCCT/OpenSCCT-Editor";
    private const string DecompSource = "https://github.com/OpenSCCT/scct-decomp";
    private const string DecompGuide = DecompSource + "/tree/main";
    private const string EnhancedSource = "https://github.com/Joshhhuaaa/EnhancedSCCTVersus";
    private const string ReloadedFeatures = "https://allypal.github.io/SCCT_Versus_Reloaded/features/";

    private sealed record ProjectEdition(string Id, string Group, string Platform, string Name, string Scope, string Summary, string Requirement);
    private static readonly ProjectEdition[] Editions =
    [
        new("ps2", "Reconstruction", "PlayStation 2", "PS2 original", "Retail / disc", "Run the console release from your own disc image and follow the reconstruction of its executables.", "Your PS2 ISO"),
        new("pc", "Reconstruction", "Windows", "PC / Steam", "Retail / PC", "Play your installed copy of Chaos Theory. Keep the original game and choose community additions for Versus.", "Your PC installation"),
        new("godot", "Game versions", "Godot 4", "OpenSCCT", "Windows / Linux", "Play Spies vs. Mercenaries in Godot with bots, replays and community maps. Build the original Versus maps from your Steam installation.", "Your Steam installation"),
        new("unreal", "Game versions", "Unreal Engine 5", UnrealEdition.Name, "Windows x64", "Play Spies vs. Mercenaries with Unreal lighting, materials and effects, using OpenSCCT’s shared simulation.", "Your Steam installation"),
    ];

    private async Task<IResult> ProjectHome(HttpContext c)
    {
        Dictionary<string, string> settings = _store.Settings();
        var body = new StringBuilder("<div class=\"project-site\">");
        if (settings.GetValueOrDefault("site.announcement") is { Length: > 0 } announcement)
            body.Append("<aside class=\"announcement\"><strong>Announcement</strong><p>").Append(H(announcement)).Append("</p></aside>");
        var release = (await _releases.GetAsync(c.RequestAborted).ConfigureAwait(false)).Entries.FirstOrDefault();
        string releaseLabel = release is null ? "Release notes" : "Release " + release.Tag;
        string releaseDate = release is null ? "" : " · " + release.Published.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        string rates = string.Concat(Measured(_progressReport.ReadEditions().EnumerateArray()
                .SelectMany(e => e.GetProperty("targets").EnumerateArray()).Select(ProgramProgress.Read))
            .Select(p => $"<p><strong>{H(CoverageRate(p.Matched, p.Total))}</strong> <span>of the {H(p.Name)} code matched</span></p>"));
        string stat = rates.Length == 0 ? "" : $"<aside class=\"hero-stat\" aria-label=\"Matching decompilation progress\">{rates}</aside>";
        body.Append($"""
            <section class="project-hero" aria-labelledby="project-title">
              <img class="hero-backdrop" src="{H(AssetUrl("/web/assets/showcase-hero.webp"))}" width="1920" height="817" fetchpriority="high" alt="">
              <div class="hero-inner"><div class="project-hero-copy">
                <a class="hero-release" href="/changelog#game-latest"><span class="release-dot"></span>{H(releaseLabel)}<span class="release-date">{H(releaseDate)}</span><span aria-hidden="true">↗</span></a>
                <h1 id="project-title">Chaos Theory <span>reconstructed.</span></h1>
                <p class="hero-summary">Play Spies vs. Mercenaries in OpenSCCT or {UnrealEdition.Name}. Follow the work to rebuild the original code, byte for byte.</p>
                <div class="hub-actions"><a class="hub-primary" href="/download">{HubIcon("download")} Download the launcher</a><a class="hub-secondary" href="/progress">{HubIcon("progress")} See progress</a></div>
                <p class="hero-requirement">Build game content from your installed Steam copy of Chaos Theory. <a href="/legal">How it works</a></p>
              </div>
              {stat}</div>
            </section>
            <div class="directory-band"><div class="band-inner" id="editions">
              <header class="hub-heading"><div><p class="hub-eyebrow">Project directory</p><h2>Choose your edition</h2></div><a href="/progress">Full report and sources ↗</a></header>
            """);
        body.Append("""<section class="edition-group" id="game-versions" aria-labelledby="game-versions-heading"><header><h3 id="game-versions-heading">Game versions</h3><p>Choose a version of Spies vs. Mercenaries.</p></header><div class="edition-library">""");
        foreach (var edition in Editions.Where(e => e.Group == "Game versions")) body.Append(LibraryCard(edition));
        body.Append("</div></section>");
        body.Append("</div></div><div class=\"workflow-band\"><div class=\"band-inner\">").Append(MatchingWorkflow())
            .Append("<div class=\"workflow-links\">").Append(Link("/projects/ps2/decomp", "PS2 matching guide →")).Append(Link("/projects/pc/decomp", "PC matching guide →")).Append("</div></div></div>")
            .Append("<div class=\"resources-band\"><div class=\"band-inner\">").Append(ReconstructionResources()).Append("</div></div>")
            .Append("""
              <div class="updates-band"><div class="band-inner"><section aria-labelledby="news-heading"><header class="hub-heading"><div><p class="hub-eyebrow">Development</p><h2 id="news-heading">Project updates</h2></div><a href="/changelog">All updates →</a></header><div class="hub-resources">
              """)
            .Append(Resource("/changelog#game-latest", releaseLabel + releaseDate, "Changes to OpenSCCT, the launcher and the tools for building content from Steam."))
            .Append(Resource(UnrealSource + "/releases", "Unreal releases", "Windows builds, engine changes and the history of the Unreal modernisation."))
            .Append(Resource(DecompSource + "/tree/main/reports", "Reconstruction reports", "Read the measurements and compiler evidence behind each original target."))
            .Append("</div></section></div></div><div class=\"legal-band\"><div class=\"band-inner\">").Append(LegalSection()).Append("</div></div></div>");
        return Show(c, "OpenSCCT: Splinter Cell Chaos Theory Spies vs. Mercenaries", "home", body.ToString(), structuredData: SiteData(),
            description: "Play Splinter Cell: Chaos Theory's Spies vs. Mercenaries on modern Windows and Linux. OpenSCCT is a free fan project with online matches, bots and maps.");
    }

    private static string HubIcon(string name)
    {
        string lines = name switch
        {
            "download" => "<path d='M12 3v12m-5-5 5 5 5-5M4 16v4h16v-4'/>",
            "progress" => "<path d='M3 20h18M5 16v-4m6 4V8m6 8V4'/>",
            _ => "<path d='M5 12h14m-6-6 6 6-6 6'/>"
        };
        return $"<svg class='hub-icon' viewBox='0 0 24 24' fill='none' stroke='currentColor' stroke-width='1.8' stroke-linecap='round' stroke-linejoin='round' aria-hidden='true'>{lines}</svg>";
    }

    private static string EditionImage(ProjectEdition edition) => AssetUrl("/web/assets/showcase-edition-" + edition.Id + ".webp");

    private static string LibraryCard(ProjectEdition edition)
    {
        string image = EditionImage(edition);
        string href = edition.Id == "godot" ? "/changelog#game-latest" : UnrealSource + "/releases";
        string details = $"<p class='card-release'><span class='release-dot'></span>{H(edition.Scope)} {Link(href, "Release notes ↗")}</p>";
        return $"""
            <article class="library-card">
              <a href="/projects/{edition.Id}" class="library-image" aria-label="Explore {H(edition.Name)}"><img src="{H(image)}" width="1000" height="563" loading="lazy" alt=""></a>
              <div class="library-copy"><p class="edition-platform">{H(edition.Platform)}</p><h4><a href="/projects/{edition.Id}">{H(edition.Name)} {HubIcon("arrow")}</a></h4>
                <p>{H(edition.Summary)}</p>{details}</div>
            </article>
            """;
    }

    private static string Resource(string url, string title, string description) =>
        $"<article class=\"hub-resource\"><h3>{Link(url, title)}</h3><p>{H(description)}</p></article>";

    private static string ProjectHeading(string section, string title, string description) =>
        $"<header class=\"hub-page-head\"><p class=\"project-kicker\">{H(section)}</p><h1>{H(title)}</h1><p>{H(description)}</p></header>";

    private IResult Edition(HttpContext c)
    {
        ProjectEdition? edition = Editions.FirstOrDefault(e => e.Id == c.Request.RouteValues["edition"]?.ToString());
        if (edition is null)
            return Show(c, "Project unavailable", "projects", ProjectHeading("Projects", "Project unavailable", "Choose an edition from the project directory.") +
                Link("/", "Browse projects", "button secondary"), status: 404);
        (string title, string text)[] steps;
        string scope, source, status, proof, proofLabel;
        switch (edition.Id)
        {
            case "ps2":
            case "pc":
                return Results.Redirect("/projects/" + edition.Id + "/decomp");
            case "godot":
                steps = [("Install the Steam game", "Install Chaos Theory with its Versus files on this computer."),
                    ("Build the original maps", "Under Game versions, choose OpenSCCT and select your installed Steam copy. Setup builds 11 match maps, eight tutorial maps and two front-end packages locally."),
                    ("Play or add a map", "Choose Play for the stock rotation. Open Maps for optional Enhanced variants and community maps.")];
                scope = "Godot 4 handles rendering, sound and input. OpenSCCT’s simulation supports offline bot matches, online play and replays of Spies vs. Mercenaries.";
                source = HubSource + "/tree/main/game"; status = "Windows and Linux"; proof = "/changelog#game-latest"; proofLabel = "Godot release notes"; break;
            case "unreal":
                steps = [("Install Chaos Theory", "Install the Steam version with Versus on your Windows PC."),
                    ("Set up Unreal", $"Under Experimental, choose {UnrealEdition.Name} to install the client. Open its setup window, select your Steam game folder and run the Unreal content converter."),
                    ("Start a match", "Launch the Unreal client with the locally built stock maps. Community map downloads and maps you compile with OpenSCCT Editor are optional.")];
                scope = "OpenSCCT’s shared simulation drives Spies vs. Mercenaries. Unreal Engine 5 handles lighting, materials, effects and the presentation of your locally converted maps and characters.";
                source = UnrealSource; status = "Windows x64"; proof = UnrealSource + "/releases"; proofLabel = "Unreal release notes"; break;
            default:
                throw new InvalidDataException("No setup guide for " + edition.Id);
        }
        var body = new StringBuilder($"""
            <div class="project-site edition-page"><section class="edition-hero">
              <img class="edition-backdrop" src="{H(EditionImage(edition))}" width="1000" height="563" alt="">
              <div class="edition-hero-copy"><a class="hub-back" href="/#game-versions">← {H(edition.Group)}</a>
              <p class="hub-eyebrow">{H(edition.Platform)} · {H(status)}</p><h1>{H(edition.Name)}</h1><p>{H(edition.Summary)}</p>
              <div class="hub-actions"><a class="hub-primary" href="/download">{HubIcon("download")} Download launcher</a>
              <a class="hub-secondary" href="/mods?edition={edition.Id}">Mods for this edition</a></div></div></section>
              <section class="hub-section" id="setup"><header class="hub-heading"><div><p class="hub-eyebrow">{H(edition.Requirement)}</p><h2>Getting started</h2></div></header><ol class="setup-cards">
            """);
        foreach (var (title, text) in steps) body.Append($"<li><h3>{H(title)}</h3><p>{H(text)}</p></li>");
        body.Append("</ol></section><section class='hub-section scope-band'><div><h2>Project scope</h2><p>").Append(H(scope)).Append("</p><div class='hub-link-row'>")
            .Append(Link(proof, proofLabel + " →")).Append(Link("/progress#" + edition.Id, "Progress report")).Append(Link(source, "Project source")).Append("</div></div>");
        {
            string shot = edition.Id == "unreal" ? "showcase-unreal-aquarius.webp" : "showcase-bots.webp";
            string caption = edition.Id == "unreal" ? $"Aquarius in {UnrealEdition.Name}, built from an installed Steam copy." : "A co-op boost in OpenSCCT’s night vision.";
            body.Append($"<figure class='edition-shot'><img src='{H(AssetUrl("/web/assets/" + shot))}' width='1200' height='675' loading='lazy' alt='{H(caption)}'><figcaption>{H(caption)}</figcaption></figure>");
        }
        body.Append("</section>");
        if (edition.Id == "ps2") body.Append(Link(HubSource + "/blob/main/docs/editions/ps2.md", "Disc setup and supported serials →", "hub-back"));
        return Show(c, edition.Name + " for " + edition.Scope, "projects", body.Append("</div>").ToString(), description: edition.Summary,
            image: "/web/assets/showcase-edition-" + edition.Id + ".webp");
    }

    private static string GuideSection(string id, string eyebrow, string title, string description, string links) =>
        $"<section id=\"{H(id)}\" class=\"hub-entry {H(id)}\"><p class=\"edition-platform\">{H(eyebrow)}</p><div><h2>{H(title)}</h2><p>{H(description)}</p><div class=\"hub-link-row\">{links}</div></div></section>";

    private IResult Tools(HttpContext c) => Show(c, "Chaos Theory map editor and decompilation tools", "tools", "<div class=\"project-site\">" +
        ProjectHeading("Development", "Tools & resources", "Find the matching guides for each original, the tools used to study retail executables and the editors for community maps.") +
        ReconstructionResources() + "<header class=\"hub-heading\"><h2>Map authoring and modding</h2></header>" +
        "<div class=\"hub-list\">" +
        GuideSection("maps", "Map authoring", "OpenSCCT Editor", "Edit geometry, lighting and objectives. Export a compiled map and playtest it with the target client.",
            Link("/wiki/editor", "Editor manual") + Link(EditorSource, "Editor source")) +
        GuideSection("retail-maps", "PC / Steam", "SCCT Map Manager", "Download and manage original, Enhanced and community maps for the retail PC Versus game.",
            Link("https://github.com/OpenSCCT/SCCT-Map-Manager", "Map Manager") + Link("https://github.com/OpenSCCT/SCCT-Maps", "Map collection")) + "</div></div>",
        description: "Map editors, map managers and decompilation tools for Splinter Cell: Chaos Theory on PC and PlayStation 2.");

    private readonly ProjectProgressReport _progressReport = new(options.ResolvePath(ProjectProgressReport.Filename), options.ProgressReportUrl);

    // One square of the code grid. Every program uses the same size, so a bigger program draws a bigger grid.
    private const int GridCellBytes = 16 * 1024;
    private const int GridColumns = 50;

    /// <summary>One executable of the report. Matched code counts once its original compiler and flags are proven.</summary>
    private sealed record ProgramProgress(string Name, string Scope, string Evidence, long Matched, long Functions, long Unconfirmed, long UnconfirmedFunctions, long Total)
    {
        public static ProgramProgress Read(JsonElement target)
        {
            JsonElement total = target.GetProperty("total_bytes");
            return new(target.GetProperty("label").GetString()!.Split(" · ", 2, StringSplitOptions.None)[^1],
                target.GetProperty("scope").GetString()!, DecompSource + "/blob/main/" + target.GetProperty("evidence").GetString(),
                target.GetProperty("matched_bytes").GetInt64(), target.GetProperty("matched_units").GetInt64(),
                target.GetProperty("candidate_bytes").GetInt64(), target.GetProperty("candidate_units").GetInt64(),
                total.ValueKind == JsonValueKind.Number ? total.GetInt64() : 0);
        }
    }

    /// <summary>The programs that have a percentage, the most complete first.</summary>
    private static IEnumerable<ProgramProgress> Measured(IEnumerable<ProgramProgress> programs) =>
        programs.Where(p => p.Total > 0).OrderByDescending(p => (decimal)p.Matched / p.Total);

    /// <summary>A share rounded down, as the project's README shows it, so nothing reads 100% before it is finished.</summary>
    private static string CoverageRate(long bytes, long total)
    {
        decimal percent = Math.Floor(10000m * bytes / total) / 100m;
        return bytes > 0 && percent == 0 ? "<0.01%" : percent.ToString("0.00", CultureInfo.InvariantCulture) + "%";
    }

    private static string Functions(long count) => N(count) + (count == 1 ? " function" : " functions");

    /// <summary>The program's code as equal squares: matched, then unconfirmed, then what is left.</summary>
    private static string CodeGrid(ProgramProgress program)
    {
        long cells = (program.Total + GridCellBytes - 1) / GridCellBytes;
        if (cells > 5000) return ""; // Far above any retail program: a wrong total must not build a huge page.
        // Rounded down, except that the last square covers less than 16 KB: it is filled once every byte is.
        long Filled(long bytes) => bytes == program.Total ? cells : bytes / GridCellBytes;
        long matched = Filled(program.Matched);
        long rebuilt = Filled(program.Matched + program.Unconfirmed);
        StringBuilder done = new(), unconfirmed = new(), left = new();
        for (int i = 0; i < cells; i++)
            (i < matched ? done : i < rebuilt ? unconfirmed : left).Append(CultureInfo.InvariantCulture, $"M{i % GridColumns} {i / GridColumns}h.84v.84h-.84z");
        long rows = (cells + GridColumns - 1) / GridColumns;
        return $"""
            <svg class="code-grid" viewBox="0 0 {GridColumns} {rows}" role="img" aria-label="{H(program.Name)}: {CoverageRate(program.Matched, program.Total)} of the code is matched">
              <path class="grid-left" d="{left}"/><path class="grid-unconfirmed" d="{unconfirmed}"/><path class="grid-matched" d="{done}"/>
            </svg>
            """;
    }

    private static string ProgramPanel(ProgramProgress program)
    {
        string unconfirmed = program.Unconfirmed > 0
            ? $"<p>Another {CoverageRate(program.Unconfirmed, program.Total)} matches too. The compiler settings the original used still need to be confirmed.</p>"
            : "";
        return $"""
            <article class="program">
              <header><h3>{H(program.Name)}</h3><p class="program-rate"><strong>{H(CoverageRate(program.Matched, program.Total))}</strong> matched</p></header>
              {CodeGrid(program)}
              <div class="program-notes"><p>{Functions(program.Functions)} rebuilt so far.</p>{unconfirmed}</div>
            </article>
            """;
    }

    private static string UnmeasuredPrograms(IReadOnlyList<ProgramProgress> programs)
    {
        long functions = programs.Sum(p => p.Functions + p.UnconfirmedFunctions);
        string started = functions == 0 ? "No functions match yet." : functions == 1 ? "One function matches so far." : Functions(functions) + " match so far.";
        return $"<p class=\"program-pending\">There is no percentage for this version yet. The amount of code in each file on the disc has to be worked out first. {started}</p>";
    }

    private IResult ProjectProgress(HttpContext c)
    {
        JsonElement editions = _progressReport.ReadEditions();
        string updated = _progressReport.Checked is { } time ? $" Last checked {Time(time.ToUnixTimeSeconds())}." : "";
        var body = new StringBuilder($"""
            <div class="project-site progress-page">
              <header class="hub-page-head"><h1>Rebuilding the original game</h1>
                <p>The code of Splinter Cell Chaos Theory is being rewritten, one piece at a time. A piece counts as matched when it compiles into exactly the same bytes as the original game.</p></header>
              <ul class="grid-key"><li class="key-matched">Matched</li><li class="key-unconfirmed">Matches, settings not confirmed</li><li class="key-left">Still to do</li></ul>
              <p class="grid-note">Each square is 16 KB of the game’s code. The squares show how much is done, not which parts.</p>
            """);
        var rows = new List<string[]>();
        // Programs with a percentage come first.
        foreach (var edition in editions.EnumerateArray()
                     .Select(e => (Id: e.GetProperty("id").GetString()!, Programs: e.GetProperty("targets").EnumerateArray().Select(ProgramProgress.Read).ToList()))
                     .OrderByDescending(e => e.Programs.Any(p => p.Total > 0)))
        {
            string name = edition.Id == "ps2" ? "PlayStation 2 game" : "PC game";
            body.Append($"<section id=\"{H(edition.Id)}\" class=\"hub-section\"><header class=\"hub-heading\"><h2>{name}</h2>{Link("/projects/" + edition.Id + "/decomp", "How it’s matched")}</header>");
            foreach (ProgramProgress program in Measured(edition.Programs))
                body.Append(ProgramPanel(program));
            List<ProgramProgress> pending = edition.Programs.FindAll(p => p.Total <= 0);
            if (pending.Count > 0) body.Append(UnmeasuredPrograms(pending));
            body.Append("</section>");
            rows.AddRange(edition.Programs.Select(p => new[]
            {
                Link(p.Evidence, (edition.Id == "ps2" ? "PS2: " : "PC: ") + p.Name), H(p.Scope),
                H(N(p.Matched) + (p.Total > 0 ? " / " + N(p.Total) : "")) + " bytes", Functions(p.Functions),
                N(p.Unconfirmed) + " bytes, " + Functions(p.UnconfirmedFunctions),
            }));
        }
        body.Append("<details class=\"exact-numbers\"><summary>Exact numbers</summary>")
            .Append(Table(["Program", "What it is", "Matched code", "Matched functions", "Settings not confirmed"], rows)).Append("</details>")
            .Append($"<p class=\"grid-note\">These numbers come from {Link(DecompSource + "/blob/main/reports/progress.json", "the report on GitHub")} and update by themselves.{updated}</p>")
            .Append("<section class=\"hub-section\"><header class=\"hub-heading\"><h2>Versions you can play now</h2></header>")
            .Append("<p>These are separate from the work above. They are new versions of Spies vs. Mercenaries with their own code.</p>")
            .Append(GuideSection("godot", "Godot 4", "OpenSCCT", "Has the most features. Runs on Windows, with experimental Linux support.",
                Link("/projects/godot", "About this version") + Link("/changelog#game-latest", "What’s new") + Link("/improvements", "Features")))
            .Append(GuideSection("unreal", "Unreal Engine 5", UnrealEdition.Name, "Has new lighting, materials and effects. Runs on Windows.",
                Link("/projects/unreal", "About this version") + Link(UnrealSource + "/releases", "What’s new") + Link(UnrealSource + "/issues", "Known problems")))
            .Append("</section></div>");
        return Show(c, "Splinter Cell Chaos Theory decompilation progress", "progress", body.ToString(),
            description: "See how much of Splinter Cell: Chaos Theory has been decompiled into source code that compiles to the same bytes as the PC and PlayStation 2 originals.");
    }
}
