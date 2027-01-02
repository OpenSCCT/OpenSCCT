using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Launch;
using OpenScct.Launcher.Settings;
using OpenScct.Launcher.Shell;
using OpenScct.Launcher.Versioning;
using Xunit;

namespace OpenScct.Launcher.Tests;

/// <summary>Installing, updating and the checks beside them, as the window sees them, with fake servers, programs and time.</summary>
public sealed class LauncherInstallTests
{
    // ---- install and update ----------------------------------------------------------------------------------------

    [Fact]
    public void AFreshInstallGetsTheGameAndItsFilesAndThenPlays()
    {
        using var shell = new ShellFixture();
        shell.Release("0.8.188");
        shell.Start();
        Assert.Equal(("OpenSCCT isn’t installed", "Version 0.8.188", "Install"), (shell.Blade().Heading, shell.Blade().Detail, shell.Blade().Main.Text));

        shell.Press("Install");
        shell.Until(() => shell.Blade().Work is not null);
        Assert.NotNull(shell.Blade().Work!.Cancel);
        shell.Until(() => shell.Blade().Heading == "Ready to play");
        shell.Press("Play");
        shell.Until(() => shell.Programs.Started.Count == 1);

        Assert.Contains(shell.Programs.Started[0].ArgumentList, a => a.StartsWith("--svm-content=", StringComparison.Ordinal));
        shell.Until(() => shell.Blade().Running);
        Assert.Contains("minimise", shell.Platform.Done);
    }

    [Fact]
    public void AnUpdateIsMeasuredInstalledAndNamedWhileItRuns()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Release("0.8.188", notes: "- New");
        shell.Start();
        shell.Until(() => shell.Blade().Detail.EndsWith("to download", StringComparison.Ordinal));
        Assert.Equal("Update ready", shell.Blade().ShortStatus);
        TaskCompletionSource go = ShellFixture.Hold(shell, "win-x64.zip");

        shell.Press("Update");
        shell.Until(() => shell.Blade().Work?.Title == "Downloading 0.8.188");
        Assert.False(shell.Blade(LauncherProduct.Editor).Main.Enabled);
        Assert.Equal("OpenSCCT is being updated.", shell.Blade(LauncherProduct.Editor).Detail);
        go.SetResult();
        shell.Until(() => shell.Blade().Heading == "Ready to play");

        Assert.Equal("Version 0.8.188", shell.Blade().Detail);
        Assert.Null(shell.State.Notice);
    }

    [Fact]
    public void AFailedDownloadIsResumedFromTheSameButton()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Release("0.8.188");
        shell.Start();
        bool fail = true;
        shell.Before = (url, _) => fail && url.EndsWith("win-x64.zip", StringComparison.Ordinal) ? throw new HttpRequestException("reset") : Task.FromResult<HttpResponseMessage?>(null);

        shell.Press("Update");
        shell.Until(() => shell.Blade().Severity == Severity.Error);
        Assert.Equal(("The download stopped", "Try again"), (shell.Blade().Heading, shell.Blade().Main.Text));
        Assert.Contains(shell.Blade().Links, l => l.Text == "Play without updating");
        fail = false;
        shell.Press("Try again");
        shell.Until(() => shell.Blade().Heading == "Ready to play");
        Assert.True(File.Exists(Path.Combine(shell.Layout.Root, "launcher.log")));
    }

    [Fact]
    public void CancelShowsStoppingAndLeavesTheUpdate()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Release("0.8.188");
        shell.Start();
        ShellFixture.Hold(shell, "win-x64.zip");
        shell.Press("Update");
        shell.Until(() => shell.Blade().Work?.Title == "Downloading 0.8.188");

        shell.Press("Cancel");
        Assert.Equal((true, null), (shell.Blade().Work!.Stopping, shell.Blade().Work!.Cancel));
        shell.Until(() => shell.Blade().Work is null);

        Assert.Equal("Update 0.8.188 is ready", shell.Blade().Heading);
        Assert.Equal(Severity.Info, shell.Blade().Severity);
    }

    [Fact]
    public void AnUpdateBehindARunningGameWaitsAndStartsAfterIt()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Release("0.8.188");
        shell.Start();
        TaskCompletionSource go = ShellFixture.Hold(shell, "win-x64.zip");
        shell.Press("Update");
        shell.Until(() => shell.Blade().Work?.Title == "Downloading 0.8.188");
        shell.RunGame();
        go.SetResult();

        shell.Until(() => shell.Blade().Work is null);
        shell.Until(() => shell.State.Notice is not null);
        Assert.Contains("starts after you close", shell.State.Notice!.Text, StringComparison.Ordinal);
        shell.Pass(4);
        Assert.Equal(("OpenSCCT is running", "Show game"), (shell.Blade().Heading, shell.Blade().Main.Text));
        shell.Press("Show game");
        shell.Until(() => shell.Programs.Shown.Count > 0);
        Assert.Empty(shell.Programs.Started);

        shell.Games.Games.Clear();
        shell.Pass(4);
        shell.Until(() => shell.Blade().Detail == "Version 0.8.188" && shell.State.Notice is null);
        Assert.Equal("0.8.188", shell.Model.Shell.Store.Current()!.ToString());
    }

    [Fact]
    public void AnotherCopyOfTheGameHoldsTheFilesAndNotTheProgram()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Release("0.8.188");
        shell.Games.Games.Add(new RunningGame(9, Path.Combine(shell.Layout.Root, "..", "a checkout", "OpenSCCT.exe")));
        shell.Start();
        shell.Pass(4);

        // It is not the installed game, so that one updates and starts at once.
        Assert.False(shell.Blade().Running);
        shell.Press("Update");
        shell.Until(() => shell.Blade().Work is null && shell.Blade().Detail == "Version 0.8.188");
        Assert.Null(shell.Model.Shell.Local.GamePending);

        ((ActionRow)shell.Row("Remove the game")).Action.Run();
        shell.Answer("Remove the game");
        shell.Until(() => shell.State.Notice is { Severity: Severity.Warning });
        Assert.Equal("Another copy of OpenSCCT is running. Close it, then remove OpenSCCT again.", shell.State.Notice!.Text);
        Assert.Null(shell.State.Notice.Action);
        Assert.Equal("0.8.188", shell.Model.Shell.Store.Current()!.ToString());

        shell.Press("Play");
        shell.Until(() => shell.Programs.Started.Count == 1);
    }

    [Fact]
    public void NewGameFilesAreAnUpdateOfTheirOwn()
    {
        using var shell = new ShellFixture();
        shell.Release("0.8.188");
        shell.Start();
        shell.Press("Install");
        shell.Until(() => shell.Blade().Heading == "Ready to play");
        shell.Content.Change("chars");
        shell.Pass(601);
        shell.Until(() => shell.Blade().Heading == "New game files are ready");
        Assert.Contains(shell.Blade().Links, l => l.Text == "Play without updating");

        shell.Press("Update");
        shell.Until(() => shell.Blade().Heading == "Ready to play");
    }

    [Fact]
    public void ADamagedInstallIsRepaired()
    {
        using ShellFixture shell = ShellFixture.Playable("0.8.188");
        File.WriteAllText(Path.Combine(shell.Model.Shell.Store.DirOf(SemVersion.Parse("0.8.188")), "openscct-build.json"), "{}");
        shell.Release("0.8.188");
        shell.Start();
        Assert.Equal(("OpenSCCT needs repair", "Repair"), (shell.Blade().Heading, shell.Blade().Main.Text));

        shell.Press("Repair");
        shell.Until(() => shell.Blade().Heading == "Ready to play" && shell.State.Notice is not null);

        Assert.Equal("exe 0.8.188", File.ReadAllText(Path.Combine(shell.Model.Shell.Store.DirOf(SemVersion.Parse("0.8.188")), "OpenSCCT.exe")));
    }

    // ---- checks ----------------------------------------------------------------------------------------------------

    [Fact]
    public void ASlowCheckNeverStandsInTheWayOfPlay()
    {
        using ShellFixture shell = ShellFixture.Playable();
        ShellFixture.Hold(shell, "github");
        shell.Model.Start();
        shell.Until(() => shell.Model.Shell.Checks.IsRunning(CheckList.Game));
        Assert.Equal(("Play", true, null), (shell.Blade().Main.Text, shell.Blade().Main.Enabled, shell.Blade().Work));

        shell.Press("Play");
        shell.Until(() => shell.Blade().Main.Text == "Starting");
        shell.Pass(3);
        Assert.Empty(shell.Programs.Started);
        shell.Pass(3);
        shell.Until(() => shell.Programs.Started.Count == 1);
    }

    [Fact]
    public void PlayAsksAboutANewUpdateAndPlayWithoutUpdatingStartsAtOnce()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Release("0.8.170");
        shell.Start();
        shell.Release("0.8.188");
        shell.Time.Advance(TimeSpan.FromMinutes(11));

        shell.Press("Play");
        shell.Answer("Cancel");
        shell.Ui.Quiet();
        Assert.Empty(shell.Programs.Started);
        shell.Until(() => shell.Blade().Heading == "Update 0.8.188 is ready");

        shell.Before = (_, _) => throw new InvalidOperationException("Nothing is asked before the start.");
        shell.Press("Play without updating");
        shell.Until(() => shell.Programs.Started.Count == 1);
        Assert.Null(shell.State.Question);
    }

    [Fact]
    public void NoAnswerIsAConnectionProblemAndIsTriedAgain()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Before = (url, _) => url.Contains("OpenSCCT/OpenSCCT/releases", StringComparison.Ordinal) ? throw new TaskCanceledException() : Task.FromResult<HttpResponseMessage?>(null);
        shell.Start();

        Assert.Equal("Version 0.8.170. GitHub did not answer in time.", shell.Blade().Detail);
        Assert.Equal(("Play", true), (shell.Blade().Main.Text, shell.Blade().Main.Enabled));
        Assert.Null(shell.State.Notice);
        shell.Before = null;
        shell.Release("0.8.188");
        shell.Pass(63);
        shell.Until(() => shell.Blade().Heading == "Update 0.8.188 is ready");
    }

    [Fact]
    public void HiddenProductsAreNotReadUntilTheyAreTurnedOn()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Start();
        shell.Pass(601);

        Assert.Equal(0, shell.Count("OpenSCCT-Unreal"));
        Assert.Equal([LauncherProduct.Game, LauncherProduct.Editor], shell.State.Blades.Select(b => b.Product));
        shell.Switch("OpenSCCT Unreal", true);
        shell.Switch("Chaos Theory PC", true);
        shell.Switch("Chaos Theory PS2", true);
        shell.Until(() => shell.Count("OpenSCCT-Unreal") == 1);
        Assert.Equal(5, shell.State.Blades.Count);
        Assert.Equal((true, true, true), LauncherSettings.Load(shell.Layout.Settings) is var s ? (s.ShowUnreal, s.ShowRetail, s.ShowPs2) : default);
    }

    [Fact]
    public void WithTheSwitchOffNothingIsReadByItself()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Settings(s => s.SetChecks(false));
        shell.Release("0.8.188");
        shell.Start();
        shell.Pass(700);
        Assert.Empty(shell.Asked);

        shell.Press(((ActionRow)shell.State.Settings[0].Rows.Single(r => r is ActionRow { Action.Text: "Check" or "Check now" })).Action);
        shell.Until(() => shell.Blade().Heading == "Update 0.8.188 is ready");
        shell.Until(() => shell.State.Notice is not null);
        Assert.Equal("There are updates for OpenSCCT.", shell.State.Notice!.Text);
    }

    [Fact]
    public void AnEditorReleaseThatCannotBeReadTouchesOnlyTheEditor()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Editor.Offline = true;
        shell.Start();
        shell.Until(() => shell.Checked(CheckList.Editor));

        Assert.Equal("GitHub could not be reached. Check your internet connection.", shell.Blade(LauncherProduct.Editor).Detail);
        Assert.Equal("Version 0.8.170", shell.Blade().Detail);
        Assert.Null(shell.State.Notice);
    }
}

/// <summary>The Editor, the Unreal build, website links and closing, as the window sees them, with fake servers, programs and time.</summary>
public sealed class LauncherWorkTests
{
    private static readonly string UnrealName = OpenScct.Launcher.Unreal.UnrealService.ProcessNames[0];

    private const string Session = "0123456789abcdef0123456789abcdef";

    // ---- the Editor and Unreal -------------------------------------------------------------------------------------

    [Fact]
    public void TheEditorBringsTheGameAndItsFiles()
    {
        using var shell = new ShellFixture();
        shell.Release("0.8.188");
        shell.Start();
        shell.Until(() => shell.Blade(LauncherProduct.Editor).Detail.StartsWith("Version", StringComparison.Ordinal));

        shell.Press("Install", LauncherProduct.Editor);
        shell.Until(() => shell.Blade(LauncherProduct.Editor).Heading == "Ready to open");
        Assert.Equal("Ready to play", shell.Blade().Heading);
        shell.Press("Open", LauncherProduct.Editor);
        shell.Until(() => shell.Programs.Started.Count == 1);
        shell.Until(() => shell.Blade(LauncherProduct.Editor).Running);
        Assert.Equal("Show Editor", shell.Blade(LauncherProduct.Editor).Main.Text);
    }

    [Fact]
    public void TheUnrealBuildIsInstalledAndBuiltWithProgress()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.HaveSteam();
        shell.RuntimeMissing = true;
        shell.Settings(s => s.ShowUnreal = true);
        shell.Unreal.AddVersion("0.1.11", UnrealServiceTests.Zip("0.1.11", paks: true));
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        shell.Programs.Console = async (info, line, cancel) =>
        {
            Assert.Contains("--non-interactive", info.ArgumentList);
            line("12/49  characters 1.2 s");
            await go.Task.WaitAsync(cancel);
            UnrealServiceTests.SteamFiles(shell.Layout);
            return (0, string.Empty);
        };
        shell.Start();
        shell.Until(() => shell.Checked(CheckList.Unreal));

        shell.Press("Install", LauncherProduct.Unreal);
        shell.Until(() => shell.Blade(LauncherProduct.Unreal).Work is { Title: "Building game files", Fraction: not null });
        Assert.StartsWith("12 of 49 steps", shell.Blade(LauncherProduct.Unreal).Work!.Detail, StringComparison.Ordinal);
        Assert.True(shell.Blade().Main.Enabled);
        go.SetResult();
        shell.Until(() => shell.Blade(LauncherProduct.Unreal).Heading == "Ready to play");

        shell.Press("Play", LauncherProduct.Unreal);
        shell.Programs.Installer = () => { shell.RuntimeMissing = false; return 0; };
        shell.Answer("Install");
        shell.Until(() => shell.Programs.Started.Count == 1);
    }

    [Fact]
    public void AFailedUnrealBuildIsToldInWordsAndBuiltAgain()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.HaveSteam();
        shell.Settings(s => s.ShowUnreal = true);
        shell.Unreal.AddVersion("0.1.11", UnrealServiceTests.Zip("0.1.11", paks: true));
        shell.Programs.Console = (_, _, _) => Task.FromResult((1, "Traceback: KeyError 'x'"));
        shell.Start();
        shell.Until(() => shell.Checked(CheckList.Unreal));

        shell.Press("Install", LauncherProduct.Unreal);
        shell.Until(() => shell.Blade(LauncherProduct.Unreal).Severity == Severity.Error);

        Assert.DoesNotContain("Traceback", shell.Blade(LauncherProduct.Unreal).Detail, StringComparison.Ordinal);
        Assert.Contains("Traceback", File.ReadAllText(Path.Combine(shell.Layout.Root, "launcher.log")), StringComparison.Ordinal);
        shell.Programs.Console = (_, _, _) => { UnrealServiceTests.SteamFiles(shell.Layout); return Task.FromResult((0, string.Empty)); };
        shell.Press("Try again", LauncherProduct.Unreal);
        shell.Until(() => shell.Blade(LauncherProduct.Unreal).Heading == "Ready to play");
    }

    [Fact]
    public void AWaitingUnrealUpdateStartsAfterTheGameAndBuildsItsFiles()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.HaveSteam();
        shell.Settings(s => s.ShowUnreal = true);
        shell.Unreal.AddVersion("0.1.11", UnrealServiceTests.Zip("0.1.11", paks: true));
        int builds = 0;
        shell.Programs.Console = (_, _, _) => { builds++; UnrealServiceTests.SteamFiles(shell.Layout); return Task.FromResult((0, string.Empty)); };
        shell.Start();
        shell.Until(() => shell.Checked(CheckList.Unreal));
        shell.Press("Install", LauncherProduct.Unreal);
        shell.Until(() => shell.Blade(LauncherProduct.Unreal).Heading == "Ready to play");
        shell.Unreal.AddVersion("0.1.12", UnrealServiceTests.Zip("0.1.12", paks: true));
        shell.UnrealRuns = true;
        shell.Programs.Running[50] = UnrealName;
        shell.Pass(601);
        shell.Until(() => shell.Blade(LauncherProduct.Unreal).Detail == "Updates wait until you close it");

        // The update began before the game did, so the install ends while it runs.
        shell.Programs.Running.Clear();
        shell.Pass(4);
        shell.Press("Update", LauncherProduct.Unreal);
        shell.Until(() => shell.State.Notice?.Text.Contains("0.1.12 is installed", StringComparison.Ordinal) == true);
        shell.Programs.Running[50] = UnrealName;
        File.Delete(Path.Combine(shell.Layout.Unreal, "content", OpenScct.Maps.SteamContentInstall.PointerFile));
        shell.UnrealRuns = false;
        shell.Programs.Running.Clear();
        shell.Pass(4);
        shell.Until(() => shell.Blade(LauncherProduct.Unreal) is { Heading: "Ready to play", Detail: "Version 0.1.12" } && builds == 2);
    }

    [Fact]
    public void ARunningEditorIsNamedAndNeverClosedUnasked()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.EditorRuns = true;
        shell.Start();
        shell.Until(() => shell.Checked(CheckList.Editor));

        shell.Press("Install", LauncherProduct.Editor);
        shell.Until(() => shell.Blade(LauncherProduct.Editor).Severity == Severity.Error);
        Assert.StartsWith("Save your work and close the Editor", shell.Blade(LauncherProduct.Editor).Detail, StringComparison.Ordinal);
        shell.Press("Close it for me", LauncherProduct.Editor);
        shell.Answer("Cancel");
        shell.EditorRuns = false;
        shell.Press("Try again", LauncherProduct.Editor);
        shell.Until(() => shell.Blade(LauncherProduct.Editor).Heading == "Ready to open");
    }

    [Fact]
    public void TheOriginalsAreStartedAndShownWhileTheyRun()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.HaveSteam();
        string disc = Ps2EditionTests.WriteIso(shell.Content.Dir, "disc.iso", "SLES_532.87"), emulator = shell.Content.Dir.Combine("pcsx2.exe");
        Ps2EditionTests.WriteEmulator(emulator);
        new OpenScct.Launcher.Ps2.Ps2Edition(disc, emulator).Save(shell.Layout.Root);
        shell.Settings(s => (s.ShowRetail, s.ShowPs2) = (true, true));
        shell.Start();
        Assert.Equal("Found in Steam", shell.Blade(LauncherProduct.RetailPc).Heading);

        shell.Press("Play Versus", LauncherProduct.RetailPc);
        shell.Until(() => shell.Blade(LauncherProduct.RetailPc).Running);
        shell.Press("Play", LauncherProduct.Ps2);
        shell.Until(() => shell.Blade(LauncherProduct.Ps2).Running);
        Assert.Equal(["SCCT_Versus", "pcsx2"], shell.Programs.Started.Select(p => Path.GetFileNameWithoutExtension(p.FileName)));
        shell.Press("Show game", LauncherProduct.Ps2);
        shell.Until(() => shell.Programs.Shown.Count == 1);
        Assert.Equal(2, shell.Programs.Started.Count);
    }

    // ---- links -----------------------------------------------------------------------------------------------------

    [Fact]
    public void ASessionFromTheWebsiteStartsTheGameWithIt()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Start();
        shell.Model.ShowPage(LauncherPage.Settings);

        shell.Model.Open(new LauncherRequest(LauncherRequestKind.Join, Session));
        shell.Until(() => shell.Programs.Started.Count == 1);

        Assert.Contains(shell.Programs.Started[0].ArgumentList, a => a.EndsWith(Session, StringComparison.Ordinal));
        Assert.Contains("front", shell.Platform.Done);
        shell.Until(() => shell.State.Notice is null);
    }

    [Fact]
    public async Task ALinkWaitsForAQuestionAndCanBeDismissed()
    {
        using var shell = new ShellFixture();
        shell.Release("0.8.188");
        shell.Start();
        Task<bool> question = shell.Model.Shell.Questions.ConfirmAsync("Remove?", "", "Remove");
        shell.Model.ShowPage(LauncherPage.Settings);

        shell.Model.Open(new LauncherRequest(LauncherRequestKind.Join, Session));
        shell.Ui.Quiet();
        Assert.Equal((LauncherPage.Settings, null), (shell.State.Page, shell.State.Notice));
        shell.Answer("Cancel");
        shell.Until(() => shell.State.Notice is not null);
        Assert.Equal("Install OpenSCCT to join the session from the website.", shell.State.Notice!.Text);
        Assert.Equal(LauncherPage.Play, shell.State.Page);

        shell.Press(shell.State.Notice.Dismiss);
        shell.Press("Install");
        shell.Until(() => shell.Blade().Heading == "Ready to play");
        shell.Ui.Quiet();
        Assert.Empty(shell.Programs.Started);
        Assert.False(await question);
    }

    [Fact]
    public void AnInstallGoesOnToTheSessionThatWaitsForIt()
    {
        using var shell = new ShellFixture();
        shell.Release("0.8.188");
        shell.Start();
        shell.Model.Open(new LauncherRequest(LauncherRequestKind.Join, Session));
        shell.Until(() => shell.State.Notice is not null);

        shell.Press("Install");
        shell.Model.ShowPage(LauncherPage.Maps);
        shell.Until(() => shell.Programs.Started.Count == 1);

        Assert.Contains(shell.Programs.Started[0].ArgumentList, a => a.EndsWith(Session, StringComparison.Ordinal));
        Assert.Equal(LauncherPage.Maps, shell.State.Page);
    }

    [Fact]
    public void ARunningGameTakesTheSessionItself()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.RunGame();
        string? sent = null;
        shell.SendToGame = id => { sent = id; return Task.FromResult(true); };
        shell.Start();

        shell.Model.Open(new LauncherRequest(LauncherRequestKind.Join, Session));
        shell.Until(() => sent is not null && shell.Platform.Done.Contains("minimise"));

        Assert.Equal(Session, sent);
        Assert.Empty(shell.Programs.Started);
        Assert.Null(shell.State.Notice);
    }

    [Fact]
    public void EverySettingsRowOfASectionHasItsOwnName()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.HaveSteam();
        shell.HaveEnhanced(shell.Content.Dir.Combine("desktop", "Enhanced SCCT Versus 2.0"));
        shell.Settings(s => s.ShowRetail = s.ShowPs2 = s.ShowUnreal = true);
        shell.Start();

        Assert.Equal("Found on your desktop", ((ActionRow)shell.Row("Play the Enhanced SCCT Versus you have")).About);
        Assert.Equal("Opens its website", ((ActionRow)shell.Row("Get Enhanced SCCT Versus")).About);
        Assert.All(shell.State.Settings, s => Assert.Equal(s.Rows.Count, s.Rows.Select(r => r.Name).Distinct().Count()));
    }

    [Fact]
    public void TheNoticesOpenAsAFile()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Start();
        shell.Press(((ActionRow)shell.Row("Third-party notices")).Action);
        string file = Path.Combine(shell.Layout.Root, "THIRD-PARTY-NOTICES.txt");
        shell.Until(() => shell.Platform.Done.Contains("file " + file));
        Assert.Equal("licences", File.ReadAllText(file));
    }

    [Fact]
    public void ButtonsThatLeadSomewhereSayIt()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Settings(s => s.ShowUnreal = true);
        shell.Start();
        UiAction[] leading = shell.State.Blades.SelectMany(b => b.Links).Where(l => l.Text is "Maps" or "What’s new").ToArray();
        Assert.Equal(4, leading.Length);
        Assert.All(leading, l => Assert.Equal(ActionIcon.Open, l.Icon));
    }

    [Fact]
    public void OtherLinksTurnTheirPage()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Start();

        shell.Model.Open(new LauncherRequest(LauncherRequestKind.Show));
        Assert.Equal(["front"], shell.Platform.Done);
        shell.Model.Open(new LauncherRequest(LauncherRequestKind.UnrealEdition));
        shell.Until(() => shell.State.Selected == LauncherProduct.Unreal);
        Assert.True(LauncherSettings.Load(shell.Layout.Settings).ShowUnreal);
        shell.Model.Open(new LauncherRequest(LauncherRequestKind.Map, ContentFixture.ExtraA));
        shell.Until(() => shell.State.Maps.Highlight == ContentFixture.ExtraA);
        Assert.Equal((LauncherPage.Maps, 1), (shell.State.Page, shell.State.Maps.Cards.Count));
        shell.Model.Open(new LauncherRequest(LauncherRequestKind.Map, "Nowhere"));
        shell.Until(() => shell.State.Notice is not null);
        Assert.Equal(("The map Nowhere is not in the map list.", 2), (shell.State.Notice!.Text, shell.State.Maps.Cards.Count));
    }

    // ---- closing ---------------------------------------------------------------------------------------------------

    [Fact]
    public void ClosingDuringWorkAsksAndTheSecondCloseDoesNotCutItOff()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Release("0.8.188");
        shell.Start();
        ShellFixture.Hold(shell, "win-x64.zip");
        shell.Press("Update");
        shell.Until(() => shell.Blade().Work?.Title == "Downloading 0.8.188");

        Assert.False(shell.Model.RequestClose());
        shell.Answer("Keep going");
        shell.Ui.Quiet();
        Assert.NotNull(shell.Blade().Work);
        Assert.False(shell.Model.RequestClose());
        Assert.False(shell.Model.RequestClose());
        shell.Answer("Stop and close");
        Assert.DoesNotContain("close", shell.Platform.Done);
        shell.Until(() => shell.Platform.Done.Contains("close"));
        Assert.True(shell.Model.RequestClose());
    }

    [Fact]
    public void ClosingIsImmediateWithoutWorkAndWhenTheSystemShutsDown()
    {
        using (ShellFixture idle = ShellFixture.Playable())
        {
            idle.Start();
            Assert.True(idle.Model.RequestClose());
        }

        using ShellFixture shell = ShellFixture.Playable();
        shell.Release("0.8.188");
        shell.Start();
        ShellFixture.Hold(shell, "win-x64.zip");
        shell.Press("Update");
        shell.Until(() => shell.Blade().Work?.Title == "Downloading 0.8.188");
        shell.Model.SystemClosing();
        Assert.True(shell.Model.RequestClose());
        Assert.Null(shell.State.Question);
    }
}

/// <summary>Settings, release notes and the launcher's own update, as the window sees them, with fake servers, programs and time.</summary>
public sealed class LauncherPageTests
{
    // ---- settings --------------------------------------------------------------------------------------------------

    [Fact]
    public void SwitchesAreSavedForEveryProductAndTheFilmIsRemembered()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Start();

        shell.Switch("Check for updates when the launcher opens", false);
        shell.Switch("Offer preview versions", true);
        shell.Model.SetFilmPlaying(false);
        shell.Model.SelectProduct(LauncherProduct.Editor);
        shell.Ui.Quiet();

        LauncherSettings saved = LauncherSettings.Load(shell.Layout.Settings);
        Assert.False(saved.CheckOnStart || saved.EditorCheckOnStart || saved.UnrealCheckOnStart || saved.FilmPlaying || shell.State.FilmPlaying);
        Assert.True(saved.IncludePrereleases && saved.EditorIncludePrereleases && saved.UnrealIncludePrereleases);
        Assert.Equal("Editor", saved.SelectedProduct);
    }

    [Fact]
    public void PreviewsAreOfferedOnlyWithTheirSwitch()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Release("0.8.189", preview: true);
        shell.Start();
        Assert.Equal("Ready to play", shell.Blade().Heading);

        shell.Switch("Offer preview versions", true);
        shell.Until(() => shell.Blade().Heading == "Update 0.8.189 is ready");
        shell.Switch("Offer preview versions", false);
        shell.Until(() => shell.Blade().Heading == "Ready to play");
    }

    [Fact]
    public void AnOldPreviewChoiceOfOneProductDoesNotOverruleTheSwitch()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Settings(s => (s.ShowUnreal, s.UnrealIncludePrereleases) = (true, true));
        shell.Unreal.AddVersion("0.1.11", UnrealServiceTests.Zip("0.1.11"));
        shell.Unreal.AddVersion("0.1.12-beta.1", UnrealServiceTests.Zip("0.1.12-beta.1"));
        shell.Start();
        shell.Until(() => shell.Checked(CheckList.Unreal));
        shell.Until(() => shell.Blade(LauncherProduct.Unreal).Detail == "Version 0.1.11");

        shell.Switch("Offer preview versions", true);
        shell.Until(() => shell.Blade(LauncherProduct.Unreal).Detail == "Version 0.1.12-beta.1");
    }

    [Fact]
    public void TheLauncherClosesForTheGameOnlyWhenAskedTo()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Settings(s => s.CloseOnPlay = true);
        shell.Start();

        shell.Press("Play");
        shell.Until(() => shell.Platform.Done.Contains("close"));
        Assert.DoesNotContain("minimise", shell.Platform.Done);
    }

    [Fact]
    public void ThePageHasTheExtraGamesFirstOnTheRight()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Start();

        Assert.Equal(["Launcher", "Game files"], shell.State.Settings.Where(s => s.Column == 0).Take(2).Select(s => s.Title));
        Assert.Equal("Extra games", shell.State.Settings.First(s => s.Column == 1).Title);
        Assert.Equal(2, ((ChoiceRow)shell.Row("Monitor")).Choice.Options.Count);
        foreach (SettingRow row in shell.State.Settings.SelectMany(s => s.Rows)) Assert.DoesNotContain("Godot", row.Name + row.About, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RemovingTheGameAsksFirstAndKeepsTheSettings()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Release("0.8.188");
        shell.Start();

        shell.Press(((ActionRow)shell.Row("Remove the game")).Action);
        shell.Answer("Remove the game");
        shell.Until(() => shell.State.Notice?.Text == "OpenSCCT was removed.");

        Assert.Equal("OpenSCCT isn’t installed", shell.Blade().Heading);
        Assert.False(Directory.Exists(Path.Combine(shell.Layout.Content, "builds")));
        Assert.True(File.Exists(shell.Layout.Settings) || LauncherSettings.Load(shell.Layout.Settings).CheckOnStart);
    }

    [Fact]
    public void LinuxHasTheGameAloneAndCanGoBack()
    {
        using var shell = new ShellFixture(LauncherPlatform.LinuxX64);
        shell.HaveGame("0.8.170", "0.8.188");
        shell.HaveFiles();
        shell.Start();
        Assert.Equal([LauncherProduct.Game], shell.State.Blades.Select(b => b.Product));
        Assert.DoesNotContain(shell.State.Settings.SelectMany(s => s.Rows), r => r.Name is "OpenSCCT Unreal" or "Remove the Editor" or "Monitor");

        shell.Press(((ActionRow)shell.Row("Use the version before")).Action);
        shell.Answer("Go back");
        shell.Until(() => shell.Blade().Detail == "Version 0.8.170");
        shell.Model.Open(new LauncherRequest(LauncherRequestKind.UnrealEdition));
        shell.Until(() => shell.State.Notice?.Text == "OpenSCCT Unreal runs on Windows only.");
    }

    [Fact]
    public void AGoodInstallCanBeCheckedAndRepairedFromSettings()
    {
        using ShellFixture shell = ShellFixture.Playable("0.8.188");
        shell.Release("0.8.188");
        shell.Start();

        shell.Press(((ActionRow)shell.Row("Check and repair the game")).Action);
        shell.Until(() => shell.State.Notice is not null);

        Assert.Equal("OpenSCCT was checked, and its files are in order.", shell.State.Notice!.Text);
        Assert.Equal("exe 0.8.188", File.ReadAllText(Path.Combine(shell.Model.Shell.Store.DirOf(SemVersion.Parse("0.8.188")), "OpenSCCT.exe")));
    }

    // ---- what's new ------------------------------------------------------------------------------------------------

    [Fact]
    public void NotesComeFromTheLastListWhenOffline()
    {
        using var shell = new ShellFixture();
        shell.HaveGame("0.8.170");
        shell.HaveFiles();
        shell.Release("0.8.170", notes: "## Fixes\n- **One** thing");
        shell.Release("0.8.188", notes: "- Another");
        shell.Release("0.8.189", preview: true, notes: "- Early");
        shell.Start();
        using var later = new LauncherModel(new LauncherHost
        {
            Layout = shell.Layout, Http = new HttpClient(new FakeHandler(_ => throw new HttpRequestException("offline"))), Version = "0.9.28", GameUserData = shell.UserData,
            FindSteam = () => null, Time = shell.Time, Games = shell.Games, Programs = shell.Programs,
        }, shell.Platform);

        later.ShowPage(LauncherPage.News);
        shell.Until(() => later.State.News.Entries.Count == 2);

        Assert.Equal(["0.8.188", "0.8.170"], later.State.News.Entries.Select(e => e.Version));
        NewsEntry old = later.State.News.Entries[1];
        Assert.True(old.Installed);
        Assert.Equal([new NewsItem("Fixes", true), new NewsItem("One thing", Bullet: true, Marked: "**One** thing")], old.Items);
        Assert.Equal([LauncherProduct.Game, LauncherProduct.Editor], later.State.News.Tabs.Select(t => t.Product));
    }

    // ---- the launcher itself ---------------------------------------------------------------------------------------

    [Fact]
    public void TheLauncherUpdatesItselfInTheFooter()
    {
        using ShellFixture shell = ShellFixture.Playable("0.8.188");
        string exe = shell.Content.Dir.Combine("OpenSCCT.Launcher.exe");
        File.WriteAllText(exe, "launcher 0.9.28");
        shell.Executable = exe;
        shell.Release("0.8.188", launcher: "0.9.29");
        shell.Start();
        shell.Until(() => shell.State.Launcher.Action?.Text == "Restart to finish");
        Assert.Equal("Launcher 0.9.29 is ready", shell.State.Launcher.Text);
        Assert.Equal("Ready to play", shell.Blade().Heading);

        shell.Press(shell.State.Launcher.Action);
        shell.Until(() => shell.Platform.Restarted is not null);

        Assert.Equal("launcher 0.9.29", File.ReadAllText(shell.Platform.Restarted!.Value.Exe));
        Assert.Equal([LauncherArguments.AfterUpdateFlag], shell.Platform.Restarted.Value.Arguments);
        Assert.True(shell.Model.RequestClose());
    }

    [Fact]
    public void ABadLauncherNeverFailsTheGame()
    {
        using ShellFixture shell = ShellFixture.Playable("0.8.188");
        string exe = shell.Content.Dir.Combine("OpenSCCT.Launcher.exe");
        File.WriteAllText(exe, "launcher 0.9.28");
        shell.Executable = exe;
        shell.Release("0.8.188", launcher: "0.9.29", badLauncher: true);
        shell.Start();
        shell.Until(() => shell.State.Launcher.Action?.Text == "Try again");

        Assert.Equal("The launcher was not updated. The download was damaged and has been deleted. Try again.", shell.State.Launcher.Text);
        Assert.Equal(("Ready to play", "Version 0.8.188", null), (shell.Blade().Heading, shell.Blade().Detail, shell.State.Notice));
        int asked = shell.Count("OpenSCCT.Launcher-0.9.29-win-x64.exe");
        shell.Pass(601);
        Assert.Equal(asked, shell.Count("OpenSCCT.Launcher-0.9.29-win-x64.exe"));
    }

    [Fact]
    public void ALauncherThatDoesNotStartIsPutBack()
    {
        using ShellFixture shell = ShellFixture.Playable("0.8.188");
        string exe = shell.Content.Dir.Combine("OpenSCCT.Launcher.exe");
        File.WriteAllText(exe, "launcher 0.9.28");
        shell.Executable = exe;
        shell.Platform.RestartProblem = new InvalidOperationException("blocked");
        shell.Release("0.8.188", launcher: "0.9.29");
        shell.Start();
        shell.Until(() => shell.State.Launcher.Action?.Text == "Restart to finish");

        shell.Press(shell.State.Launcher.Action);
        shell.Until(() => shell.State.Launcher.Text == "The new launcher did not start. Try again.");

        Assert.Equal("launcher 0.9.28", File.ReadAllText(exe));
        Assert.Equal("Restart to finish", shell.State.Launcher.Action!.Text);
    }

    [Fact]
    public void AProblemFromTheStartIsShown()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.StartProblem = "Website links could not be set up.";
        shell.Start();

        Assert.Equal((Severity.Warning, "Website links could not be set up."), (shell.State.Notice!.Severity, shell.State.Notice.Text));
    }
}
