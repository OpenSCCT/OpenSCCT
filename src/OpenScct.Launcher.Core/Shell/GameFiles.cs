using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.Versioning;
using OpenScct.Maps;

namespace OpenScct.Launcher.Shell;

/// <summary>The steps of an install that fetch or build maps, characters and sounds. They run inside work of the game, the Editor or Settings.</summary>
internal sealed class GameFiles(ShellContext shell)
{
    /// <summary>Downloads what is missing or has changed. Goes on where an earlier download stopped.</summary>
    /// <param name="again">Fetch everything, changed or not.</param>
    public async Task DownloadAsync(Work work, bool again = false)
    {
        work.Phase("Downloading game files", "Reading the list of files");
        ContentIndex index = await Task.Run(() => shell.Packs.FetchIndexAsync(work.Token), work.Token);
        shell.Index = index;
        var progress = new Direct<ContentDownloadProgress>(p =>
        {
            shell.MapProgress = p;
            work.Report(s => new WorkStatus(
            p.Step switch { ContentStep.Checking => "Checking game files", _ => "Downloading game files" },
            p.Total > 0 ? Wording.Progress(p.Received, p.Total, p.BytesPerSecond) : p.Title,
            p.Total > 0 ? p.Fraction : null) { Received = p.Received, Total = p.Total });
        });
        MapQueueResult? maps;
        try
        {
            maps = await Task.Run(() =>
            {
                // The game can have been installed a moment ago, as a step of the same work.
                SemVersion? game = shell.Store.Current();
                return new GameFilesDownload(shell.Content, shell.Packs, shell.Queue).RunAsync(index, shell.Host.Http, progress, work.Token, again, m => MapListing.Needs(m, game) is null);
            }, work.Token);
        }
        finally { shell.MapProgress = null; }
        work.Token.ThrowIfCancellationRequested();
        // The game can start. What is left of the other maps waits on the Maps page.
        if (maps is { Success: false }) shell.Notices.Show(Severity.Warning, MapsModel.Summary(maps), new UiAction("Open Maps", () => shell.ShowPage(LauncherPage.Maps)), "maps");
    }

    /// <summary>Builds the files from the Steam copy. The files in use stay until the new ones are complete.</summary>
    public async Task BuildAsync(Work work)
    {
        string source = shell.Local.SteamSource ?? throw new ShellException("The Steam copy of Chaos Theory was not found. Choose its folder first.");
        SemVersion version = shell.Store.Current() ?? throw new ShellException("Install OpenSCCT first.");
        if (!GodotSteamContent.SupportsClient(version)) throw new ShellException("Update OpenSCCT first.");
        work.Phase("Building game files", "Reading the Steam copy");
        var clock = new StepClock(shell, work, "Building game files");
        using ITimer tick = clock.Start();
        var progress = new Direct<ContentProgress>(p => clock.Step(p.Done, p.Total, p.Running.Count > 0 ? p.Running[0] : p.Line));
        await Task.Run(() => shell.Content.BuildAsync(shell.Store.DirOf(version), version.ToString(), source, progress, work.Token), work.Token);
    }
}

/// <summary>Reports on the calling thread. The work puts the reports in order.</summary>
internal sealed class Direct<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}

/// <summary>
/// The progress of a converter that only reports finished steps. Its last one runs for minutes, so the time of the step at
/// work is shown, and it goes on every second.
/// </summary>
internal sealed class StepClock(ShellContext shell, Work work, string title)
{
    private readonly Lock _gate = new();
    private long _since = shell.Time.GetTimestamp();
    private int _done, _total;
    private string _step = string.Empty;

    public ITimer Start() => shell.Time.CreateTimer(_ => Show(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

    public void Step(int done, int total, string step)
    {
        lock (_gate)
        {
            if (done != _done || step != _step) _since = shell.Time.GetTimestamp();
            (_done, _total, _step) = (done, total, step);
        }

        Show();
    }

    private void Show()
    {
        string detail;
        double? fraction;
        lock (_gate)
        {
            string clock = Wording.Clock(shell.Time.GetElapsedTime(_since));
            detail = _total <= 0 ? $"Reading the Steam copy, {clock}"
                : _done >= _total - 1 ? $"Finishing the last of {_total} steps, {clock}. This can take several minutes."
                : $"{_done} of {_total} steps, {clock}";
            fraction = _total > 0 ? (double)_done / _total : null;
        }

        work.Report(new WorkStatus(title, detail, fraction));
    }
}
