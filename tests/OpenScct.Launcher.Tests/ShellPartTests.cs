using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Settings;
using OpenScct.Launcher.Shell;
using OpenScct.Launcher.Update;
using Xunit;

namespace OpenScct.Launcher.Tests;

/// <summary>The work gate, the checks, questions, notices and wording, each by itself.</summary>
public sealed class ShellPartTests : IDisposable
{
    private readonly TestUi _ui = new();
    private readonly FakeTime _time = new();

    public void Dispose() => _ui.Dispose();

    // ---- the gate --------------------------------------------------------------------------------------------------

    private WorkGate Gate() => new(_time, _ui.Post, _ => { });

    private static Work Of(WorkGate gate, LauncherProduct? owner = LauncherProduct.Game) => new(gate, owner, "OpenSCCT is being updated.", new WorkStatus("Checking", ""));

    [Fact]
    public async Task OnlyOnePieceOfWorkRunsAndTheGateOpensAfterIt()
    {
        WorkGate gate = Gate();
        var end = new TaskCompletionSource();
        bool settled = false, freed = false;
        gate.Freed += () => freed = true;

        Task<WorkResult?> first = gate.RunAsync(Of(gate), _ => end.Task, () => { settled = gate.Busy; return Task.CompletedTask; });
        Assert.True(gate.Busy);
        Task<WorkResult?> second = gate.RunAsync(Of(gate), _ => throw new InvalidOperationException("must not run"), () => Task.CompletedTask);
        _ui.Until(() => second.IsCompleted);
        Assert.Null(await second);

        end.SetResult();
        _ui.Until(() => first.IsCompleted && freed);
        Assert.Equal(WorkEnd.Done, (await first)!.End);
        Assert.True(settled);
        Assert.False(gate.Busy);
    }

    [Fact]
    public void ProgressStartsAgainAtEachPhaseAndLateProgressIsDropped()
    {
        WorkGate gate = Gate();
        var end = new TaskCompletionSource();
        Work work = Of(gate);
        Task<WorkResult?> run = gate.RunAsync(work, _ => end.Task, () => Task.CompletedTask);

        work.Report(new WorkStatus("Downloading 1.0", "5 of 10 MB", 0.5));
        _ui.Quiet(0);
        Assert.Equal(0.5, work.Status.Fraction);
        work.Phase("Installing 1.0");
        _ui.Quiet(0);
        Assert.Equal(("Installing 1.0", (double?)null), (work.Status.Title, work.Status.Fraction));

        end.SetResult();
        _ui.Until(() => run.IsCompleted);
        WorkStatus last = work.Status;
        work.Report(new WorkStatus("Downloading 1.0", "10 of 10 MB", 1));
        _time.Advance(TimeSpan.FromSeconds(1));
        _ui.Quiet(0);
        Assert.Same(last, work.Status);
        Assert.Null(gate.Current);
    }

    [Fact]
    public void ProgressIsPacedAndNothingStaysHeldBack()
    {
        int shown = 0;
        var gate = new WorkGate(_time, _ui.Post, whole => shown += whole ? 0 : 1);
        Work work = Of(gate);
        _ = gate.RunAsync(work, _ => new TaskCompletionSource().Task, () => Task.CompletedTask);

        for (int i = 1; i <= 50; i++)
        {
            work.Report(new WorkStatus("Downloading", i + " MB", i / 100d));
            _ui.Quiet(0);
        }

        Assert.Equal(1, shown);
        work.Show();
        Assert.Equal(0.5, work.Status.Fraction);
    }

    [Fact]
    public async Task CancelShowsStoppingUntilTheWorkHasStopped()
    {
        WorkGate gate = Gate();
        Work work = Of(gate);
        Task<WorkResult?> run = gate.RunAsync(work, w => Task.Delay(Timeout.Infinite, w.Token), () => Task.CompletedTask);

        work.Cancel();
        Assert.True(work.Stopping);
        Assert.True(gate.Busy);
        _ui.Until(() => run.IsCompleted);
        Assert.Equal(WorkEnd.Stopped, (await run)!.End);
    }

    [Fact]
    public void AStepThatCannotStopIgnoresCancel()
    {
        WorkGate gate = Gate();
        var work = new Work(gate, LauncherProduct.Game, "x.", new WorkStatus("Installing", "", CanCancel: false));
        _ = gate.RunAsync(work, _ => new TaskCompletionSource().Task, () => Task.CompletedTask);

        work.Cancel();

        Assert.False(work.Stopping);
        Assert.False(work.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task ATimeoutIsAFailureAndNotAStopOfThePlayer()
    {
        WorkGate gate = Gate();
        Task<WorkResult?> run = gate.RunAsync(Of(gate), _ => throw new TaskCanceledException(), () => Task.CompletedTask);

        _ui.Until(() => run.IsCompleted);

        WorkResult ended = (await run)!;
        Assert.Equal(WorkEnd.Failed, ended.End);
        Assert.Equal(Problems.NoAnswer, Problems.Text(ended.Problem!));
        Assert.Equal("The download stopped", Failure.From(ended, "The update", () => { }).Heading);
    }

    [Fact]
    public void AFailureKeepsThePartAndNamesWhatStopped()
    {
        var last = new WorkStatus("Downloading", "") { Received = 23_000_000, Total = 48_000_000 };
        Failure lost = Failure.From(new WorkResult(WorkEnd.Failed, new HttpRequestException("reset"), last), "The update", () => { });
        Assert.Equal(("The download stopped", "The connection was lost. 23 of 48 MB is kept.", "Resume"), (lost.Heading, lost.Detail, lost.Retry.Text));

        Failure bad = Failure.From(new WorkResult(WorkEnd.Failed, new ShellException("The reason."), last), "The update", () => { });
        Assert.Equal(("The update stopped", "The reason.", "Try again"), (bad.Heading, bad.Detail, bad.Retry.Text));
    }

    // ---- the checks ------------------------------------------------------------------------------------------------

    private readonly Dictionary<CheckList, int> _reads = [];
    private CheckOutcome _outcome = new(null);
    private bool _automatic = true;
    private Func<CheckList, bool> _shown = _ => true;

    private CheckScheduler Checks()
    {
        var checks = new CheckScheduler(_time, l => _shown(l), () => _automatic, (list, _) =>
        {
            _reads[list] = _reads.GetValueOrDefault(list) + 1;
            return Task.FromResult(_outcome);
        }, () => { });
        checks.Start();
        _ui.Quiet(0);
        return checks;
    }

    private int ReadsAfter(CheckScheduler checks, double minutes)
    {
        _time.Advance(TimeSpan.FromMinutes(minutes));
        checks.Tick();
        _ui.Quiet(0);
        return _reads.GetValueOrDefault(CheckList.Game);
    }

    [Fact]
    public void AListIsReadAtTheStartAndEveryTenMinutes()
    {
        using CheckScheduler checks = Checks();

        Assert.Equal(1, _reads[CheckList.Game]);
        Assert.Equal(1, ReadsAfter(checks, 9.9));
        Assert.Equal(2, ReadsAfter(checks, 0.2));
    }

    [Fact]
    public void AFailedReadIsTriedAgainSoonerAndLessAndLess()
    {
        _outcome = new CheckOutcome("No connection.");
        using CheckScheduler checks = Checks();

        Assert.Equal(1, ReadsAfter(checks, 0.9));
        Assert.Equal(2, ReadsAfter(checks, 0.2));
        Assert.Equal(2, ReadsAfter(checks, 1.5));
        Assert.Equal(3, ReadsAfter(checks, 0.6));
        _outcome = new CheckOutcome(null);
        Assert.Equal(4, ReadsAfter(checks, 5.1));
        Assert.Equal(4, ReadsAfter(checks, 9));
    }

    [Fact]
    public void ARateLimitIsWaitedOut()
    {
        _outcome = new CheckOutcome("No more checks.", _time.GetUtcNow() + TimeSpan.FromMinutes(40));
        using CheckScheduler checks = Checks();

        Assert.Equal(1, ReadsAfter(checks, 39));
        Assert.Equal(2, ReadsAfter(checks, 1.1));
    }

    [Fact]
    public void HiddenListsAreNotReadAndNothingIsWithTheSwitchOff()
    {
        _shown = l => l != CheckList.Unreal;
        using CheckScheduler checks = Checks();
        ReadsAfter(checks, 60);
        Assert.False(_reads.ContainsKey(CheckList.Unreal));

        _reads.Clear();
        _automatic = false;
        ReadsAfter(checks, 60);
        Assert.Empty(_reads);
        _ = checks.ReadAsync(CheckList.Game);
        Assert.Equal(1, _reads[CheckList.Game]);
    }

    [Fact]
    public async Task OneLimitHoldsForEveryRepository()
    {
        using var dir = new TempDir();
        int asked = 0;
        using var http = new HttpClient(new FakeHandler(_ =>
        {
            asked++;
            var answer = new HttpResponseMessage(HttpStatusCode.Forbidden);
            answer.Headers.Add("X-RateLimit-Remaining", "0");
            answer.Headers.Add("X-RateLimit-Reset", (_time.GetUtcNow() + TimeSpan.FromMinutes(30)).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
            return answer;
        }));
        var limit = new GitHubRateLimit();
        var game = new GitHubReleaseClient(http, new ReleaseSource("o", "game", null), dir.Combine("a"), _time, limit);
        var editor = new GitHubReleaseClient(http, new ReleaseSource("o", "editor", null), dir.Combine("b"), _time, limit);
        CancellationToken cancel = TestContext.Current.CancellationToken;

        Assert.NotNull((await game.GetReleasesAsync(cancel)).RateLimitReset);
        ReleaseFeed second = await editor.GetReleasesAsync(cancel);

        Assert.Equal(1, asked);
        Assert.NotNull(second.RateLimitReset);
        Assert.StartsWith("GitHub allows no more checks until", Problems.Text(second), StringComparison.Ordinal);
    }

    // ---- notices and questions -------------------------------------------------------------------------------------

    [Fact]
    public void DismissingANoticeShowsTheOneBefore()
    {
        var notices = new Notices(() => { });
        bool dismissed = false;
        notices.Show(Severity.Warning, "first", key: "a", dismissed: () => dismissed = true);
        notices.Show(Severity.Error, "second", key: "b");
        notices.Show(Severity.Error, "second again", key: "b");

        Assert.Equal("second again", notices.Current!.Text);
        notices.Current.Dismiss!.Run();
        Assert.Equal("first", notices.Current!.Text);
        notices.Current.Dismiss!.Run();
        Assert.Null(notices.Current);
        Assert.True(dismissed);
    }

    [Fact]
    public async Task QuestionsComeOneAfterAnotherAndADoubleClickAnswersOnce()
    {
        var questions = new Questions(() => { });
        Task<bool> first = questions.ConfirmAsync("one", "", "Yes");
        Task<Chosen> second = questions.AskAsync("two", "", [new Answer("Go"), new Answer("Cancel")], "Keep maps", on: true);

        QuestionState one = questions.Current!;
        Assert.Equal("one", one.Title);
        Assert.Equal("Cancel", one.Answers[^1].Text);
        one.Answers[0].Run();
        one.Answers[0].Run();
        Assert.Equal("two", questions.Current!.Title);
        questions.Current.Option!.Set(false);
        questions.Current.Answers[0].Run();
        _ui.Until(() => first.IsCompleted && second.IsCompleted);

        Assert.True(await first);
        Assert.Equal(new Chosen(0, false), await second);
        Assert.Null(questions.Current);
    }

    // ---- words -----------------------------------------------------------------------------------------------------

    [Fact]
    public void RawErrorsNeverReachThePlayer()
    {
        Exception[] raw =
        [
            new HttpRequestException("No such host is known. (api.github.com:443)"), new IOException("The process cannot access the file 'C:\\x'"),
            new UnauthorizedAccessException("Access to the path 'C:\\x' is denied."), new JsonException("'<' is an invalid start of a value."),
            new NullReferenceException("Object reference not set"), new TaskCanceledException("A task was canceled."), new InvalidOperationException("Sequence contains no elements"),
            new HttpRequestException("x", null, HttpStatusCode.NotFound), new HttpRequestException("x", null, HttpStatusCode.BadGateway),
        ];
        foreach (Exception problem in raw)
        {
            string text = Problems.Text(problem);
            Assert.DoesNotContain(problem.Message, text, StringComparison.Ordinal);
            Assert.EndsWith(".", text, StringComparison.Ordinal);
        }

        Assert.Equal("The disk is full. Free some space, then try again.", Problems.Text(new IOException("x", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28)));
        Assert.Equal("Close the game.", Problems.Text(new ShellException("Close the game.")));
        Assert.Equal("The download was damaged and has been deleted. Try again.", Problems.Text(new UpdateRejectedException("a.zip does not match its published SHA-256. The download was deleted; try again.")));
    }

    [Fact]
    public void SizesAreInMegabytes()
    {
        Assert.Equal("23 of 48 MB, 12 MB/s", Wording.Progress(23_000_000, 48_000_000, 12_000_000));
        Assert.Equal("1.5 of 3.0 MB", Wording.Of(1_500_000, 3_000_000));
        Assert.Equal("1:05", Wording.Clock(TimeSpan.FromSeconds(65)));
        Assert.Equal("A, B and C", Wording.List(["A", "B", "C"]));
    }

    [Fact]
    public void ReleaseNotesBecomePlainItems()
    {
        IReadOnlyList<ReleaseNote> items = ReleaseNotesPreview.Items("## What is new\n\n- **Bots** use `vents` ([#12](https://x.test))\n- Second\n\nA line of text.\n");

        Assert.Equal(new ReleaseNote("What is new", true), items[0]);
        Assert.Contains(items, i => i.Text == "Second");
        Assert.Contains(items, i => i.Text == "A line of text.");
        Assert.All(items, i => Assert.False(i.Text.Contains('*') || i.Text.Contains('`') || i.Text.Contains('#') && !i.Text.Contains("#12", StringComparison.Ordinal) || i.Text.Contains("http", StringComparison.Ordinal)));
    }

    [Fact]
    public void TheNotesOfAReleaseKeepTheirHeadingsListsAndBoldWords()
    {
        const string notes = "# OpenSCCT 0.8.188\n\nClimbing works\nas shown.\n\n**Double Agent maps**\n\n- Poles can be grabbed. **Left** and **Right** take you\n  round them.\n- **Dawn Waves**: both panels show `the` countdown.\n\n**Known problem:**\n\n- Kinshasa.\n\n## Download\n\nDownload `x.zip` and extract it.\n";

        Assert.Equal(
        [
            new ReleaseNote("Climbing works as shown."),
            new ReleaseNote("Double Agent maps", true),
            new ReleaseNote("Poles can be grabbed. Left and Right take you round them.", false, true, "Poles can be grabbed. **Left** and **Right** take you round them."),
            new ReleaseNote("Dawn Waves: both panels show the countdown.", false, true, "**Dawn Waves**: both panels show the countdown."),
            new ReleaseNote("Known problem", true),
            new ReleaseNote("Kinshasa.", false, true),
        ], ReleaseNotesPreview.ForLauncher(notes));
        Assert.Equal([new ReleaseNote("OpenSCCT Editor 0.2.45 brings back the zoom.")], ReleaseNotesPreview.ForLauncher("OpenSCCT Editor 0.2.45 brings back the zoom."));
    }

    [Fact]
    public void ArgumentsGiveOneRequest()
    {
        LauncherArguments map = LauncherArguments.Parse(["--after-update", "openscct://maps/Aquarius"]);
        Assert.Equal((new LauncherRequest(LauncherRequestKind.Map, "Aquarius"), true, false), (map.Request, map.AfterUpdate, map.Invalid));
        Assert.Equal(LauncherRequestKind.UnrealEdition, LauncherArguments.Parse(["openscct://edition/unreal"]).Request!.Kind);
        LauncherArguments wrong = LauncherArguments.Parse(["openscct://maps/../x", "--what"]);
        Assert.Equal((null, true), (wrong.Request, wrong.Invalid));
        Assert.Equal(new LauncherArguments(null, false, false), LauncherArguments.Parse([]));
        LauncherRequest request = new(LauncherRequestKind.Map, "Aquarius");
        Assert.Equal(request, LauncherArguments.Parse(LauncherArguments.ForRestart(request)).Request);
    }

    // ---- settings --------------------------------------------------------------------------------------------------

    [Fact]
    public void OldSettingsAreReadAndUnknownOnesAreKept()
    {
        using var dir = new TempDir();
        string file = dir.Combine("launcher.json");
        File.WriteAllText(file, """{ "CheckOnStart": false, "SelectedProduct": "Retail", "ShowUnreal": true, "FromTheFuture": { "a": 1 } }""");

        LauncherSettings settings = LauncherSettings.Load(file);
        Assert.False(settings.EditorCheckOnStart || settings.UnrealCheckOnStart);
        Assert.Equal((true, null, null), (settings.ShowUnreal, settings.ShowRetail, settings.ShowPs2));
        Assert.True(settings.FilmPlaying);
        LauncherSettings copy = settings.Copy();
        copy.SetChecks(true);
        copy.SetPreviews(true);
        copy.Save(file);

        Assert.False(settings.CheckOnStart);
        using JsonDocument saved = JsonDocument.Parse(File.ReadAllText(file));
        Assert.Equal(1, saved.RootElement.GetProperty("FromTheFuture").GetProperty("a").GetInt32());
        foreach (string name in new[] { "CheckOnStart", "EditorCheckOnStart", "UnrealCheckOnStart", "IncludePrereleases", "EditorIncludePrereleases", "UnrealIncludePrereleases" })
            Assert.True(saved.RootElement.GetProperty(name).GetBoolean());
        Assert.DoesNotContain(Directory.GetFiles(dir.Path), f => f != file);
    }
}
