using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using OpenScct.Maps;
using OpenScct.Server;
using OpenScctGame.Online;

namespace OpenScctGame.UI;

/// <summary>
/// Content (OpenSCCT's own, docs/CONTENT-PACKS.md): the optional maps in OpenSCCT-Content, with what this
/// computer has. Download, Update, Stop and Remove work as the launcher's Maps window does, through
/// <see cref="ContentPacks"/>, so a download started here is the same one the lobby shows.
/// </summary>
public partial class ContentScreen : MenuPage
{
    protected override Vector2 ResponsiveReference => new(1600f, 900f);
    private LineEdit? _search;
    private ContentIndex? _shownIndex;
    private string? _shownError;
    private int _generation = -1;
    private int _catalogGeneration = ContentPacks.Generation;

    private enum MapState
    {
        Available,
        Downloaded,
        UpdateAvailable,
        InGame,
        Unlisted,
    }

    public override void _Ready()
    {
        Name = "Content";
        BuildLight();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        ProcessLight();
    }

    public override void _ExitTree()
    {
        _light?.Release();
        RefreshCatalog();
    }

    /// <summary>After a download or a removal, the game's own map list (Create a Session, the lobby) reads the folders again.</summary>
    private void RefreshCatalog()
    {
        if (ContentPacks.Generation == _catalogGeneration)
        {
            return;
        }

        _catalogGeneration = ContentPacks.Generation;
        OnlineService.Get(GetTree()).Catalog.Maps.Refresh();
    }

    private static string? JobState(ContentPacks.DownloadJob? job) =>
        job is null ? null : job.Running ? "running" : job.Done ? "done" : "error:" + job.Error;

    /// <summary>The list's maps with what is downloaded of them, then downloads the list no longer has.</summary>
    private static List<(ContentMap? Map, InstalledContent? Pack)> Catalogue(ContentIndex? index, IReadOnlyList<InstalledContent> installed)
    {
        var packs = installed.Where(p => !p.IsShared && ContentPacks.CanDownloadMap(p.Code)).ToDictionary(p => p.Code, StringComparer.OrdinalIgnoreCase);
        var rows = new List<(ContentMap? Map, InstalledContent? Pack)>();
        if (index is not null)
        {
            foreach (ContentMap m in index.PlayableMaps().Where(m => ContentPacks.CanDownloadMap(m.Code)).OrderBy(m => ContentIndex.CategoryRank(CategoryOf(m, null)))
                .ThenBy(m => m.DisplayTitle, StringComparer.OrdinalIgnoreCase))
            {
                rows.Add((m, packs.GetValueOrDefault(m.Code)));
                packs.Remove(m.Code);
            }
        }

        // Downloaded maps the list no longer has (or before it has loaded), so they can still be removed.
        rows.AddRange(packs.Values.OrderBy(p => p.Code, StringComparer.OrdinalIgnoreCase).Select(p => ((ContentMap?)null, (InstalledContent?)p)));
        return rows;
    }

    private static string CategoryOf(ContentMap? map, InstalledContent? pack) =>
        ContentIndex.ListedCategory(map?.Category ?? (pack!.Id.Split('/') is [var first, _] ? first : string.Empty), map?.Code ?? pack!.Code,
            map?.DisplayTitle ?? string.Empty);

    private static bool InGameFiles(string code) =>
        ContentPaths.SvMap is { } svmap && File.Exists(Path.Combine(svmap, code, "manifest.json"));

    private static MapState StateOf(ContentStore store, ContentMap? map, InstalledContent? pack)
    {
        if (map is null)
        {
            return MapState.Unlisted;
        }

        if (pack is not null)
        {
            return store.Has(map) ? MapState.Downloaded : MapState.UpdateAvailable;
        }

        return InGameFiles(map.Code) ? MapState.InGame : MapState.Available;
    }

    private static string Mb(long bytes) => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1048576.0:0.0} MB");
}
