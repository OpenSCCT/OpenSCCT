using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Shell;

/// <summary>The release notes of each product that is shown. Offline they come from the last list that was read.</summary>
internal sealed class NewsModel(ShellContext shell)
{
    private const int MaxReleases = 30;

    private sealed record Made(IReadOnlyList<ReleaseInfo> From, bool Previews, IReadOnlyList<(SemVersion Version, NewsEntry Entry)> Entries);

    private readonly Dictionary<LauncherProduct, IReadOnlyList<ReleaseInfo>> _known = [];
    private readonly Dictionary<LauncherProduct, Made> _made = [];
    private LauncherProduct _selected;

    private static CheckList List(LauncherProduct product) => product switch
    {
        LauncherProduct.Editor => CheckList.Editor,
        LauncherProduct.Unreal => CheckList.Unreal,
        _ => CheckList.Game,
    };

    /// <summary>The page opens with the notes of the product at hand. The original games have none.</summary>
    public void Select(LauncherProduct product)
    {
        _selected = product is LauncherProduct.Editor or LauncherProduct.Unreal && shell.Shows(product) ? product : LauncherProduct.Game;
        shell.Invalidate(Part.News);
        if (!_known.ContainsKey(_selected)) shell.Run(() => LoadAsync(_selected));
    }

    private async Task LoadAsync(LauncherProduct product)
    {
        _known[product] = await Task.Run(() => product switch
        {
            LauncherProduct.Editor => shell.Editor.KnownReleases(),
            LauncherProduct.Unreal => shell.Unreal.KnownReleases(),
            _ => shell.GitHub.KnownReleases(),
        });
        shell.Invalidate(Part.News);
    }

    public NewsState State()
    {
        if (!shell.Shows(_selected)) _selected = LauncherProduct.Game;
        var tabs = new[] { LauncherProduct.Game, LauncherProduct.Editor, LauncherProduct.Unreal }.Where(shell.Shows)
            .Select(p => new NewsTab(p, Wording.Name(p), p == _selected, () => Select(p))).ToList();
        CheckList list = List(_selected);
        bool reading = shell.Checks.IsRunning(list);
        IReadOnlyList<NewsEntry> entries = Entries(_selected);
        string? problem = shell.Checks.Last(list)?.Problem;
        var again = new UiAction(problem is null ? "Load" : Wording.TryAgain, () => _ = shell.Checks.ReadAsync(list), Enabled: !reading);
        UiMessage? message = problem is not null ? new UiMessage(Severity.Warning, entries.Count > 0 ? problem + " These are the last notes that loaded." : problem, again)
            : entries.Count > 0 || reading ? null
            : new UiMessage(Severity.Info, shell.Checks.Last(list) is null ? "The notes have not been loaded." : "No version has been published yet.", again);
        string url = _selected switch
        {
            LauncherProduct.Editor => OpenScct.Project.ProjectLinks.Website + "/changelog#editor-latest",
            LauncherProduct.Unreal => shell.Unreal.ReleasesPage,
            _ => OpenScct.Project.ProjectLinks.Website + "/changelog#game-latest",
        };
        return new NewsState(tabs, entries, new UiAction("All versions", () => shell.OpenLink(url), Icon: ActionIcon.Link), message, entries.Count == 0 && reading);
    }

    private IReadOnlyList<NewsEntry> Entries(LauncherProduct product)
    {
        (ReleaseFeed? feed, SemVersion? installed, bool previews) = product switch
        {
            LauncherProduct.Editor => (shell.EditorCheck?.Feed, shell.Local.Editor?.Version, shell.Settings.IncludePrereleases),
            LauncherProduct.Unreal => (shell.UnrealCheck?.Feed, shell.Local.Unreal?.Version, shell.Settings.IncludePrereleases),
            _ => (shell.GameCheck?.Feed, shell.Local.Game, shell.Settings.IncludePrereleases),
        };
        IReadOnlyList<ReleaseInfo> releases = feed?.Releases ?? _known.GetValueOrDefault(product, []);
        if (!_made.TryGetValue(product, out Made? made) || !ReferenceEquals(made.From, releases) || made.Previews != previews)
            _made[product] = made = new Made(releases, previews, Read(releases, previews));
        // A preview that is installed belongs to the list, whatever the setting says.
        return made.Entries.Select(e => e.Version == installed ? e.Entry with { Installed = true } : e.Entry).ToList();
    }

    private static List<(SemVersion, NewsEntry)> Read(IReadOnlyList<ReleaseInfo> releases, bool previews) => releases
        .Where(r => !r.Draft).Select(r => (Release: r, Version: SemVersion.TryParse(r.TagName, out SemVersion? version) ? version : null))
        .Where(r => r.Version is not null && (previews || !r.Release.Prerelease && !r.Version.IsPrerelease))
        .OrderByDescending(r => r.Version).Take(MaxReleases)
        .Select(r => (r.Version!, new NewsEntry(r.Version!.ToString(), r.Release.PublishedAt?.ToLocalTime().ToString("d MMMM yyyy", CultureInfo.CurrentCulture), false,
            ReleaseNotesPreview.ForLauncher(r.Release.Body).Select(i => new NewsItem(i.Text, i.Heading, i.Bullet, i.Marked)).ToList()))).ToList();
}
