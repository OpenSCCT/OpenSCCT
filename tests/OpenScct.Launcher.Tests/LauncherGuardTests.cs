using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Editor;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Settings;
using OpenScct.Launcher.Shell;
using OpenScct.Launcher.Versioning;
using OpenScct.Maps;
using Xunit;

namespace OpenScct.Launcher.Tests;

/// <summary>What must not start, block or get lost when several things happen at once.</summary>
public sealed class LauncherGuardTests
{
    private const string Session = "0123456789abcdef0123456789abcdef", UnrealName = "OpenSCCTUnreal-Win64-Shipping";
    private const string A = ContentFixture.ExtraA, B = ContentFixture.ExtraB;

    private static void Damage(ShellFixture shell, string version) =>
        File.WriteAllText(Path.Combine(shell.Model.Shell.Store.DirOf(SemVersion.Parse(version)), "openscct-build.json"), "{}");

    private static void Row(ShellFixture shell, string name) => shell.Press(((ActionRow)shell.Row(name)).Action);

    /// <summary>A playable game and a playable Unreal build.</summary>
    private static ShellFixture WithUnreal(Action? built = null)
    {
        ShellFixture shell = ShellFixture.Playable();
        shell.HaveSteam();
        shell.Settings(s => s.ShowUnreal = true);
        shell.Unreal.AddVersion("0.1.11", UnrealServiceTests.Zip("0.1.11", paks: true));
        shell.Programs.Console = (_, _, _) => { built?.Invoke(); UnrealServiceTests.SteamFiles(shell.Layout); return Task.FromResult((0, string.Empty)); };
        shell.Start();
        shell.Until(() => shell.Checked(CheckList.Unreal));
        shell.Press("Install", LauncherProduct.Unreal);
        shell.Until(() => shell.Blade(LauncherProduct.Unreal).Heading == "Ready to play");
        return shell;
    }

    /// <summary>Version 0.1.12 of the Unreal build is installed and waits for the running one.</summary>
    private static void UnrealUpdateWaits(ShellFixture shell, string version = "0.1.12", bool files = true)
    {
        shell.Unreal.AddVersion(version, UnrealServiceTests.Zip(version, paks: true));
        shell.Pass(601);
        shell.Until(() => shell.Blade(LauncherProduct.Unreal).Main.Text == "Update");
        shell.UnrealRuns = true;
        shell.Press("Update", LauncherProduct.Unreal);
        shell.Until(() => shell.State.Notice?.Text.Contains(version + " is installed", StringComparison.Ordinal) == true);
        shell.Programs.Running[50] = UnrealName;
        shell.Pass(4);
        if (!files) File.Delete(Path.Combine(shell.Layout.Unreal, "content", SteamContentInstall.PointerFile));
    }

    private static void UnrealCloses(ShellFixture shell)
    {
        shell.UnrealRuns = false;
        shell.Programs.Running.Clear();
        shell.Pass(4);
    }

    // ---- starting --------------------------------------------------------------------------------------------------

    [Fact]
    public void ADamagedGameIsNotStartedByALink()
    {
        using ShellFixture shell = ShellFixture.Playable("0.8.188");
        shell.Release("0.8.188");
        shell.Start();
        Damage(shell, "0.8.188");

        shell.Model.Open(new LauncherRequest(LauncherRequestKind.Join, Session));
        shell.Until(() => shell.State.Notice is not null);
        shell.Ui.Quiet();

        Assert.Empty(shell.Programs.Started);
        Assert.Equal("OpenSCCT needs repair", shell.Blade().Heading);
        Assert.Equal("OpenSCCT has to be made ready before you can join the session.", shell.State.Notice!.Text);
        shell.Press("Repair");
        shell.Until(() => shell.Programs.Started.Count == 1);
    }

    [Fact]
    public void PlayDoesNotStartTheGameInTheMiddleOfARepair()
    {
        using ShellFixture shell = ShellFixture.Playable("0.8.188");
        shell.Release("0.8.188");
        shell.Start();
        shell.Time.Advance(TimeSpan.FromMinutes(11));
        ShellFixture.Hold(shell, "github");
        shell.Press("Play");
        shell.Until(() => shell.Blade().Main.Text == "Starting");
        Row(shell, "Check and repair the game");
        shell.Until(() => shell.Blade().Work is not null);

        // Play gives up on the slow list after five seconds.
        shell.Pass(6);
        shell.Ui.Quiet(1000);

        Assert.Empty(shell.Programs.Started);
        Assert.NotNull(shell.Blade().Work);
    }

    [Fact]
    public void AStartedEmulatorIsKnownAfterTheLauncherWasRestarted()
    {
        using ShellFixture shell = ShellFixture.Playable();
        string disc = Ps2EditionTests.WriteIso(shell.Content.Dir, "disc.iso", "SLES_532.87"), emulator = shell.Content.Dir.Combine("pcsx2.exe");
        Ps2EditionTests.WriteEmulator(emulator);
        new OpenScct.Launcher.Ps2.Ps2Edition(disc, emulator).Save(shell.Layout.Root);
        shell.Settings(s => s.ShowPs2 = true);
        shell.Start();
        shell.Press("Play", LauncherProduct.Ps2);
        shell.Until(() => shell.Blade(LauncherProduct.Ps2).Running);

        using var later = new LauncherModel(new LauncherHost
        {
            Layout = shell.Layout, Http = new HttpClient(new FakeHandler(_ => throw new HttpRequestException("offline"))), Version = "0.9.28", GameUserData = shell.UserData,
            FindSteam = () => null, Time = shell.Time, Games = shell.Games, Programs = shell.Programs,
        }, shell.Platform);
        later.Start();
        shell.Until(() => later.Shell.Checks.Last(CheckList.Game) is not null);

        Assert.True(later.State.Blades.Single(b => b.Product == LauncherProduct.Ps2).Running);
    }

    // ---- several things at once ------------------------------------------------------------------------------------

    [Fact]
    public void AGameDownloadHoldsUpNeitherTheUnrealUpdateNorTheLookAround()
    {
        int builds = 0;
        using ShellFixture shell = WithUnreal(() => builds++);
        UnrealUpdateWaits(shell, files: false);
        shell.Release("0.8.188");
        shell.Pass(601);
        shell.Until(() => shell.Blade().Main.Text == "Update");
        TaskCompletionSource go = ShellFixture.Hold(shell, "win-x64.zip");
        shell.Press("Update");
        shell.Until(() => shell.Blade().Work?.Title == "Downloading 0.8.188");

        UnrealCloses(shell);
        shell.Until(() => shell.Model.Shell.Local.Unreal?.Version.ToString() == "0.1.12");
        Assert.NotNull(shell.Blade().Work);
        Assert.Equal(1, builds);

        // Its game files were waiting for the download to end, and are built then.
        go.SetResult();
        shell.Until(() => shell.Blade().Heading == "Ready to play");
        shell.Pass(4);
        shell.Until(() => shell.Blade(LauncherProduct.Unreal) is { Heading: "Ready to play", Detail: "Version 0.1.12" });
        Assert.Equal(2, builds);
    }

    [Fact]
    public void APreviewThatWaitsIsDroppedWhenPreviewsGoOffDuringOtherWork()
    {
        using ShellFixture shell = WithUnreal();
        shell.Switch("Offer preview versions", true);
        shell.Ui.Quiet();
        UnrealUpdateWaits(shell, "0.1.12-beta.1");
        shell.Release("0.8.188");
        shell.Pass(601);
        shell.Until(() => shell.Blade().Main.Text == "Update");
        TaskCompletionSource go = ShellFixture.Hold(shell, "win-x64.zip");
        shell.Press("Update");
        shell.Until(() => shell.Blade().Work?.Title == "Downloading 0.8.188");

        shell.Switch("Offer preview versions", false);
        shell.Until(() => shell.Model.Shell.Local.UnrealPending is null);
        Assert.DoesNotContain("beta", shell.State.Notice?.Text ?? string.Empty, StringComparison.Ordinal);
        UnrealCloses(shell);
        go.SetResult();
        shell.Until(() => shell.Blade().Heading == "Ready to play");
        shell.Pass(4);

        Assert.Equal("0.1.11", shell.Model.Shell.Unreal.Installed()!.Version.ToString());
    }

    [Fact]
    public void AGamePreviewThatWaitsIsDroppedWhenPreviewsGoOffDuringOtherWork()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Settings(s => (s.ShowUnreal, s.IncludePrereleases) = (true, true));
        shell.HaveSteam();
        shell.Unreal.AddVersion("0.1.11", UnrealServiceTests.Zip("0.1.11", paks: true));
        shell.Release("0.8.189", preview: true);
        shell.RunGame();
        shell.Start();
        shell.Until(() => shell.Checked(CheckList.Unreal));
        shell.Model.Shell.Store.InstallFromZip(WriteZip(shell, "0.8.189"), SemVersion.Parse("0.8.189"));
        shell.Model.Shell.Store.MarkPending(SemVersion.Parse("0.8.189"));
        shell.Model.Activated();
        shell.Until(() => shell.Model.Shell.Local.GamePending is not null);
        ShellFixture.Hold(shell, "-win-x64.zip");
        shell.Press("Install", LauncherProduct.Unreal);
        shell.Until(() => shell.Blade(LauncherProduct.Unreal).Work is not null);

        shell.Switch("Offer preview versions", false);
        shell.Until(() => shell.Model.Shell.Local.GamePending is null);
        shell.Games.Games.Clear();
        shell.Pass(4);

        Assert.Equal("0.8.170", shell.Model.Shell.Store.Current()!.ToString());
    }

    private static string WriteZip(ShellFixture shell, string version)
    {
        string zip = shell.Content.Dir.Combine("pending.zip");
        File.WriteAllBytes(zip, Builds.GameZip(version));
        return zip;
    }

    [Fact]
    public void ARestartOfTheLauncherKeepsOtherWorkAway()
    {
        using ShellFixture shell = ShellFixture.Playable("0.8.188");
        string exe = shell.Content.Dir.Combine("OpenSCCT.Launcher.exe");
        File.WriteAllText(exe, "launcher 0.9.28");
        shell.Executable = exe;
        shell.Release("0.8.188", launcher: "0.9.29");
        shell.Start();
        shell.Until(() => shell.State.Launcher.Action?.Text == "Restart to finish");
        ShellFixture.Hold(shell, "example.test");
        shell.Press(shell.Map(A).Main);
        shell.Until(() => shell.Map(A).State == MapCardState.Working);

        shell.Press(shell.State.Launcher.Action);
        shell.Until(() => shell.Platform.Restarted is not null);
        shell.Ui.Quiet();

        Assert.False(shell.Model.Shell.Queue.Running);
        Assert.Equal("The launcher is being restarted.", shell.Model.Shell.Busy);
        Assert.Null(shell.State.Maps.Work);
        Assert.True(shell.Model.RequestClose());

        // The new launcher goes on with the maps by itself, and the one after it does not.
        shell.Before = null;
        shell.Restart();
        shell.Until(() => { shell.Time.Advance(TimeSpan.FromSeconds(1)); return shell.State.Maps.Cards.Any(c => c.Code == A && c.State == MapCardState.Installed); });
        Assert.Empty(Directory.GetFiles(shell.Layout.Cache, "maps-go-on"));
    }

    [Fact]
    public void AProductThatIsTurnedOffStaysUntilItsWorkEnds()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.HaveSteam();
        shell.Settings(s => s.ShowUnreal = true);
        shell.Unreal.AddVersion("0.1.11", UnrealServiceTests.Zip("0.1.11", paks: true));
        shell.Start();
        shell.Until(() => shell.Checked(CheckList.Unreal));
        ShellFixture.Hold(shell, "-win-x64.zip");
        shell.Press("Install", LauncherProduct.Unreal);
        shell.Until(() => shell.Blade(LauncherProduct.Unreal).Work?.Cancel is not null);

        shell.Switch("OpenSCCT Unreal", false);
        shell.Ui.Quiet();
        Assert.False(((ToggleRow)shell.Row("OpenSCCT Unreal")).On);
        shell.Press("Cancel", LauncherProduct.Unreal);

        shell.Until(() => shell.State.Blades.All(b => b.Product != LauncherProduct.Unreal));
    }

    // ---- what stays and what goes ----------------------------------------------------------------------------------

    [Fact]
    public void AnOldFailureGoesWhenSettingsPutItRight()
    {
        using ShellFixture shell = WithUnreal();
        UnrealUpdateWaits(shell, files: false);
        var good = shell.Programs.Console;
        shell.Programs.Console = (_, _, _) => Task.FromResult((1, "no"));
        UnrealCloses(shell);
        shell.Until(() => shell.Blade(LauncherProduct.Unreal).Severity == Severity.Error);

        shell.Programs.Console = good;
        Row(shell, "Build the game files again");
        shell.Answer("Build");
        shell.Until(() => shell.State.Notice?.Text == "The Unreal game files are ready.");

        Assert.Equal("Ready to play", shell.Blade(LauncherProduct.Unreal).Heading);
    }

    [Fact]
    public void MapsInTheOldUnrealFolderAreKeptUnlessThePlayerSaysSo()
    {
        using ShellFixture shell = WithUnreal();
        string map = Path.Combine(shell.Layout.UnrealPacks, "maps", "a.pak");
        Directory.CreateDirectory(Path.GetDirectoryName(map)!);
        File.WriteAllText(map, "map");

        Row(shell, "Remove OpenSCCT Unreal");
        shell.Until(() => shell.State.Question is not null);
        Assert.Equal("Keep downloaded maps", shell.State.Question!.Option?.Name);
        shell.Answer("Remove OpenSCCT Unreal");
        shell.Until(() => shell.State.Notice?.Text == "OpenSCCT Unreal was removed.");

        Assert.Null(shell.Model.Shell.Local.Unreal);
        Assert.True(File.Exists(map));
    }

    [Fact]
    public void LockedSettingsAreReadLaterAndNeverOverwritten()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Open files stop a read on Windows only.");
        using ShellFixture shell = ShellFixture.Playable();
        shell.Settings(s => (s.ShowRetail, s.CloseOnPlay) = (true, true));
        using (new FileStream(shell.Layout.Settings, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            shell.Start();
            Assert.Contains("settings could not be read", shell.State.Notice?.Text ?? string.Empty, StringComparison.Ordinal);
            shell.Model.SelectProduct(LauncherProduct.Editor);
            shell.Ui.Quiet();
        }

        shell.Model.SetFilmPlaying(false);
        shell.Pass(4);

        LauncherSettings saved = LauncherSettings.Load(shell.Layout.Settings);
        Assert.Equal((true, true, false), (saved.ShowRetail, saved.CloseOnPlay, saved.FilmPlaying));
        Assert.Contains(shell.State.Blades, b => b.Product == LauncherProduct.RetailPc);
        Assert.Null(shell.State.Notice);
    }

    private static FileStream Lock(ShellFixture shell) => new(shell.Layout.Settings, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    /// <summary>A preview that waits to become current, and a version no one needs any more, from before the launcher starts.</summary>
    private static string PreviewAndLeftover(ShellFixture shell)
    {
        var store = new VersionStore(shell.Layout);
        store.InstallFromZip(WriteZip(shell, "0.8.189-beta.1"), SemVersion.Parse("0.8.189-beta.1"));
        store.MarkPending(SemVersion.Parse("0.8.189-beta.1"));
        string old = shell.Layout.VersionDir("0.8.150");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "OpenSCCT.exe"), "old");
        return old;
    }

    [Theory]
    [InlineData(true, "0.8.189-beta.1")]
    [InlineData(false, "0.8.170")]
    public void NothingIsDroppedWhileTheSettingsAreLocked(bool previews, string after)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Open files stop a read on Windows only.");
        using ShellFixture shell = ShellFixture.Playable();
        shell.Settings(s => s.IncludePrereleases = previews);
        string old = PreviewAndLeftover(shell);
        using (Lock(shell))
        {
            shell.Start();
            shell.Pass(7);
            Assert.Equal(("0.8.170", "0.8.189-beta.1"), (shell.Model.Shell.Store.Current()?.ToString(), shell.Model.Shell.Store.Pending()?.ToString()));
            Assert.True(Directory.Exists(old));
        }

        shell.Until(() => { shell.Time.Advance(TimeSpan.FromSeconds(1)); return shell.Model.Shell.Local.GamePending is null && !Directory.Exists(old); });
        Assert.Equal(after, shell.Model.Shell.Store.Current()!.ToString());
        Assert.Equal(after, shell.Model.Shell.Local.Game!.ToString());
    }

    [Fact]
    public void AWaitingUnrealPreviewIsKeptWhileTheSettingsAreLocked()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Open files stop a read on Windows only.");
        using ShellFixture shell = WithUnreal();
        shell.Switch("Offer preview versions", true);
        shell.Until(() => shell.Checked(CheckList.Unreal));
        UnrealUpdateWaits(shell, "0.1.12-beta.1");
        shell.Ui.Quiet();
        using (Lock(shell))
        {
            shell.Restart();
            shell.Until(() => shell.Checked(CheckList.Game));
            UnrealCloses(shell);
            shell.Pass(4);
            Assert.Equal(("0.1.11", "0.1.12-beta.1"), (shell.Model.Shell.Unreal.Installed()?.Version.ToString(), shell.Model.Shell.Unreal.Pending?.ToString()));
        }

        shell.Until(() => { shell.Time.Advance(TimeSpan.FromSeconds(1)); return shell.Model.Shell.Local.Unreal?.Version.ToString() == "0.1.12-beta.1"; });
    }

    [Fact]
    public void DamagedSettingsDropNoPreview()
    {
        using ShellFixture shell = ShellFixture.Playable();
        PreviewAndLeftover(shell);
        File.WriteAllText(shell.Layout.Settings, "{ \"IncludePrereleases\": tr");
        shell.Start();

        // It was installed by the player's choice, and those settings can never be read.
        shell.Until(() => { shell.Time.Advance(TimeSpan.FromSeconds(1)); return shell.Model.Shell.Local.Game?.ToString() == "0.8.189-beta.1"; });
    }

    [Fact]
    public void LockedSettingsThatTurnOutDamagedAreToldAsSuch()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Open files stop a read on Windows only.");
        using ShellFixture shell = ShellFixture.Playable();
        Directory.CreateDirectory(shell.Layout.Root);
        File.WriteAllText(shell.Layout.Settings, "{ \"ShowRetail\": tr");
        using (Lock(shell)) shell.Start();

        shell.Until(() => { shell.Time.Advance(TimeSpan.FromSeconds(1)); return shell.State.Notice?.Text.Contains("The old file is kept", StringComparison.Ordinal) == true; });
    }

    /// <summary>Settings that differ from the standard ones in everything the launcher builds at its start.</summary>
    private static string OtherSettings(ShellFixture shell)
    {
        string mod = shell.Content.Dir.Combine("Enhanced SCCT Versus");
        shell.HaveEnhanced(mod);
        shell.Settings(s =>
        {
            (s.ShowRetail, s.SelectedProduct, s.UnrealRepository, s.IncludePrereleases) = (true, "Retail", "someone/else", true);
            (s.Retail.ModFolder, s.Retail.UseMod) = (mod, true);
        });
        return mod;
    }

    [Fact]
    public void SettingsReadLaterRebuildWhatCameFromTheStandardOnes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Open files stop a read on Windows only.");
        using ShellFixture shell = ShellFixture.Playable();
        string mod = OtherSettings(shell);
        shell.Release("0.8.189", preview: true);
        using (Lock(shell))
        {
            shell.Start();
            Assert.Equal(LauncherProduct.Game, shell.State.Selected);
        }

        // A change of the player reads them first. Nothing false is shown in between.
        shell.Model.SetFilmPlaying(false);
        Assert.Equal((LauncherProduct.RetailPc, "Modded copy"), (shell.State.Selected, shell.Blade(LauncherProduct.RetailPc).Heading));
        Assert.Equal(mod, shell.Model.Shell.Local.Retail.Mod?.Folder);
        Assert.Equal("someone/else", shell.Model.Shell.Unreal.Repository);
        // The list was read without previews.
        shell.Until(() => { shell.Time.Advance(TimeSpan.FromSeconds(1)); return shell.Blade().Heading == "Update 0.8.189 is ready"; });
    }

    [Fact]
    public void WhatThePlayerChoseWhileTheSettingsWereLockedStays()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Open files stop a read on Windows only.");
        using ShellFixture shell = ShellFixture.Playable();
        OtherSettings(shell);
        using (Lock(shell))
        {
            shell.Start();
            shell.Model.SelectProduct(LauncherProduct.Editor);
            shell.Model.SelectProduct(LauncherProduct.Game);
            shell.Model.SetFilmPlaying(false);
        }

        shell.Until(() => { shell.Time.Advance(TimeSpan.FromSeconds(1)); return shell.State.Blades.Any(b => b.Product == LauncherProduct.RetailPc); });
        shell.Ui.Quiet();

        Assert.Equal((LauncherProduct.Game, false), (shell.State.Selected, shell.State.FilmPlaying));
        LauncherSettings saved = LauncherSettings.Load(shell.Layout.Settings);
        Assert.Equal(("Game", false, true), (saved.SelectedProduct, saved.FilmPlaying, saved.ShowRetail));
    }

    [Fact]
    public void DamagedSettingsAreKeptAsideAndThePlayerIsTold()
    {
        using ShellFixture shell = ShellFixture.Playable();
        Directory.CreateDirectory(shell.Layout.Root);
        File.WriteAllText(shell.Layout.Settings, "{ \"ShowRetail\": tr");
        shell.Start();
        Assert.Contains("settings could not be read", shell.State.Notice?.Text ?? string.Empty, StringComparison.Ordinal);

        shell.Model.SetFilmPlaying(false);

        Assert.False(LauncherSettings.Load(shell.Layout.Settings).FilmPlaying);
        string kept = Assert.Single(Directory.GetFiles(shell.Layout.Root, "launcher.json.unreadable*"));
        Assert.Equal("{ \"ShowRetail\": tr", File.ReadAllText(kept));
    }

    [Fact]
    public void UpdateAllLeavesAMapThatNeedsANewerGame()
    {
        using var shell = new ShellFixture();
        shell.HaveGame("0.8.170");
        shell.HaveFiles();
        shell.Start();
        foreach (string code in new[] { A, B })
        {
            shell.Press(shell.Map(code).Main);
            shell.Until(() => shell.Map(code).State == MapCardState.Installed);
            shell.Content.Change(code);
        }

        shell.MinimumGame[A] = "9.0.0";
        shell.Press(shell.State.Maps.Actions.Single(a => a.Text == "Reload"));
        shell.Until(() => shell.State.Maps.Updates == 2);
        UiAction all = shell.State.Maps.Actions.Single(a => a.Text == "Update all");
        Assert.Equal("1 map", all.Detail);
        shell.Press(all);
        shell.Until(() => shell.Map(B).State == MapCardState.Installed);
        shell.Ui.Quiet();

        Assert.Equal((MapCardState.UpdateAvailable, "Needs OpenSCCT 9.0.0"), (shell.Map(A).State, shell.Map(A).Status));
        Assert.DoesNotContain(shell.State.Maps.Actions, a => a.Text == "Update all");
    }

    [Fact]
    public void TheFirstDownloadLeavesAMapThatNeedsANewerGame()
    {
        using var shell = new ShellFixture();
        shell.Release("0.8.188");
        shell.MinimumGame[A] = "9.0.0";
        shell.MinimumGame[B] = "0.8.188";
        shell.Start();
        shell.Press("Install");
        shell.Until(() => shell.Blade().Heading == "Ready to play");
        shell.Until(() => shell.Map(B).State == MapCardState.Installed);

        Assert.Equal((MapCardState.Available, "Needs OpenSCCT 9.0.0"), (shell.Map(A).State, shell.Map(A).Status));
        Assert.Equal(0, shell.Count("/" + A + "/"));
        Assert.Empty(shell.Model.Shell.Queue.Items);
    }

    [Fact]
    public void DownloadingTheGameFilesAgainKeepsAMapWhoseNewCopyNeedsANewerGame()
    {
        using var shell = new ShellFixture();
        shell.Release("0.8.188");
        shell.Start();
        shell.Press("Install");
        shell.Until(() => shell.Blade().Heading == "Ready to play" && shell.Map(A).State == MapCardState.Installed && shell.Map(B).State == MapCardState.Installed);
        int before = shell.Count("/" + A + "/");
        shell.Content.Change(A);
        shell.Content.Change(B);
        shell.MinimumGame[A] = "9.0.0";

        Row(shell, "Download game files again");
        shell.Answer("Download");
        shell.Until(() => shell.State.Notice?.Text == "The game files are ready.");

        Assert.Equal(before, shell.Count("/" + A + "/"));
        Assert.NotNull(shell.Model.Shell.Packs.InstalledMap(A));
        Assert.Equal((MapCardState.UpdateAvailable, MapCardState.Installed), (shell.Map(A).State, shell.Map(B).State));
    }

    [Fact]
    public void DownloadAllTakesTheMapsThatAreShownAndMissing()
    {
        using var shell = new ShellFixture();
        shell.HaveGame("0.8.170");
        shell.HaveFiles();
        shell.MinimumGame[B] = "9.0.0";
        shell.Start();
        Assert.Equal(1, shell.State.Maps.Cards.Count(c => c.Main.Text == "Download" && c.Main.Enabled));
        UiAction all = shell.State.Maps.Actions.Single(a => a.Text == "Download all");
        Assert.StartsWith("1 map, ", all.Detail, StringComparison.Ordinal);
        UiChoice order = shell.State.Maps.Choices.Single(c => c.Name == "Order");
        order.Select(order.Options.ToList().IndexOf("Not installed first"));

        shell.Press(all);
        shell.Until(() => shell.Map(A).State == MapCardState.Installed);
        shell.Ui.Quiet();

        Assert.Null(shell.State.Question);
        Assert.Equal(MapCardState.Available, shell.Map(B).State);
        Assert.DoesNotContain(shell.State.Maps.Actions, a => a.Text == "Download all");
        Assert.Equal([B, A], shell.State.Maps.Cards.Select(c => c.Code).Where(c => c is A or B));
    }

    [Fact]
    public void MoreThanAGigabyteIsAskedAboutFirst()
    {
        using var shell = new ShellFixture { MapSize = 700_000_000 };
        shell.HaveGame("0.8.170");
        shell.HaveFiles();
        shell.Start();
        shell.Press(shell.State.Maps.Actions.Single(a => a.Text == "Download all"));
        shell.Until(() => shell.State.Question is not null);
        Assert.Equal("Download 2 maps?", shell.State.Question!.Title);
        Assert.Contains("1400 MB", shell.State.Question.Text, StringComparison.Ordinal);
        shell.Answer("Cancel");
        shell.Ui.Quiet();
        Assert.Equal(MapCardState.Available, shell.Map(A).State);
    }

    // ---- a version that was withdrawn ------------------------------------------------------------------------------

    [Fact]
    public void AWithdrawnVersionIsNamedAndReplacedOnlyWhenThePlayerWants()
    {
        using ShellFixture shell = ShellFixture.Playable("0.8.189");
        shell.Release("0.8.188");
        shell.Start();
        Assert.Equal(("Ready to play", "Version 0.8.189 is not published any more. It still plays.", "Play"), (shell.Blade().Heading, shell.Blade().Detail, shell.Blade().Main.Text));
        shell.Pass(1300);
        Assert.Equal("0.8.189", shell.Model.Shell.Store.Current()!.ToString());

        shell.Press("Use version 0.8.188");
        shell.Answer("Use version 0.8.188");
        shell.Until(() => shell.State.Notice?.Text == "OpenSCCT 0.8.188 is in use now.");

        Assert.Equal(("Ready to play", "Version 0.8.188"), (shell.Blade().Heading, shell.Blade().Detail));
        Assert.Equal("0.8.188", shell.Model.Shell.Store.Current()!.ToString());
    }

    [Fact]
    public void AWithdrawnVersionIsNotReplacedUnderARunningGame()
    {
        using ShellFixture shell = ShellFixture.Playable("0.8.189");
        shell.Release("0.8.188");
        shell.Start();
        shell.Press("Use version 0.8.188");
        shell.RunGame();
        shell.Answer("Use version 0.8.188");
        shell.Until(() => shell.Model.Shell.Gate.Current is null && shell.State.Question is null && shell.Checked(CheckList.Game));
        shell.Ui.Quiet(300);
        Assert.Equal("0.8.189", shell.Model.Shell.Store.Current()!.ToString());
        Assert.Null(shell.Model.Shell.Store.Pending());
    }

    [Fact]
    public void AnInstalledPreviewAndAnOldListAreNoWithdrawal()
    {
        using ShellFixture shell = ShellFixture.Playable("0.8.189");
        shell.Release("0.8.188");
        shell.Release("0.8.189", preview: true);
        shell.Start();
        Assert.Equal("Version 0.8.189", shell.Blade().Detail);
    }

    // ---- the Editor ------------------------------------------------------------------------------------------------

    private static ShellFixture WithEditor()
    {
        ShellFixture shell = ShellFixture.Playable();
        shell.Start();
        shell.Until(() => shell.Checked(CheckList.Editor));
        shell.Press("Install", LauncherProduct.Editor);
        shell.Until(() => shell.Blade(LauncherProduct.Editor).Heading == "Ready to open");
        return shell;
    }

    [Fact]
    public void AnEditorWhoseFileListIsDamagedCanBeRemoved()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The Editor runs on Windows only.");
        using ShellFixture shell = WithEditor();
        File.WriteAllText(Path.Combine(shell.Layout.Editor, "version.json"), "{");
        File.WriteAllText(Path.Combine(shell.Layout.Editor, "my-map.osmap"), "user work");

        Row(shell, "Remove the Editor");
        shell.Answer("Remove the Editor");
        shell.Until(() => shell.State.Notice is not null);

        Assert.Equal(Severity.Info, shell.State.Notice!.Severity);
        Assert.False(Directory.Exists(shell.Layout.Editor));
        string kept = Assert.Single(Directory.GetDirectories(shell.Layout.Root, "editor-preserved-*"));
        Assert.Equal("user work", File.ReadAllText(Path.Combine(kept, "my-map.osmap")));
        Assert.Equal("Open folder", shell.State.Notice.Action?.Text);
    }

    [Fact]
    public void AnEditorTheLauncherDidNotInstallIsRefusedBeforeTheGameIsDownloaded()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The Editor runs on Windows only.");
        using ShellFixture shell = WithEditor();
        string manifest = Path.Combine(shell.Layout.Editor, "version.json");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("\"" + EditorVersion(shell) + "\"", "\"0.2.53\"", StringComparison.Ordinal));
        File.Delete(Path.Combine(shell.Layout.Editor, EditorService.ManagedMarker));
        Directory.Delete(Path.Combine(shell.Layout.Content, SteamContentInstall.BuildsDirectory), true);
        shell.Model.Activated();
        shell.Until(() => shell.Blade(LauncherProduct.Editor).Main.Text is "Update" or "Install");
        int asked = shell.Count("example.test");

        shell.Press(shell.Blade(LauncherProduct.Editor).Main);
        shell.Until(() => shell.Blade(LauncherProduct.Editor).Severity == Severity.Error);

        Assert.Contains("did not install this Editor", shell.Blade(LauncherProduct.Editor).Detail, StringComparison.Ordinal);
        Assert.Equal(asked, shell.Count("example.test"));
    }

    private static string EditorVersion(ShellFixture shell) => shell.Model.Shell.Editor.Installed()!.Version.ToString();

    // ---- what is said ----------------------------------------------------------------------------------------------

    [Fact]
    public void ARepairThatInstallsAnUpdateSaysSo()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Release("0.8.188");
        shell.Start();
        Row(shell, "Check and repair the game");
        shell.Until(() => shell.State.Notice is not null);
        Assert.Equal("OpenSCCT 0.8.188 is installed.", shell.State.Notice!.Text);
    }

    [Fact]
    public void AnInstalledPreviewCanBeRepairedWithPreviewsOff()
    {
        using ShellFixture shell = ShellFixture.Playable("0.8.189");
        shell.Release("0.8.188");
        shell.Release("0.8.189", preview: true);
        shell.Start();
        Row(shell, "Check and repair the game");
        shell.Until(() => shell.State.Notice is not null || shell.Blade().Severity == Severity.Error);
        Assert.Equal("OpenSCCT was checked, and its files are in order.", shell.State.Notice?.Text);
    }

    [Fact]
    public void ALookForUpdatesDoesNotCallAMissingGameUpToDate()
    {
        using var shell = new ShellFixture();
        shell.Release("0.8.188");
        shell.Start();
        Row(shell, "Check for updates now");
        shell.Until(() => shell.State.Notice is not null);
        Assert.Equal("OpenSCCT is not installed yet.", shell.State.Notice!.Text);

        shell.HaveGame("0.8.188");
        Row(shell, "Check for updates now");
        shell.Until(() => shell.State.Notice!.Text != "OpenSCCT is not installed yet.");
        Assert.Equal("There are no updates. OpenSCCT is not ready to play yet.", shell.State.Notice!.Text);
    }

    [Fact]
    public void ALinkWaitsInWordsWhenThePlayerStopsAtTheQuestion()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Release("0.8.170");
        shell.Start();
        shell.Release("0.8.188");
        shell.Time.Advance(TimeSpan.FromMinutes(11));
        shell.Model.Open(new LauncherRequest(LauncherRequestKind.Join, Session));
        shell.Answer("Cancel");
        shell.Until(() => shell.State.Question is null);
        shell.Ui.Quiet();

        Assert.Empty(shell.Programs.Started);
        Assert.Equal("The session from the website waits. Choose Join when you are ready.", shell.State.Notice?.Text);
        shell.Press("Join without updating");
        shell.Until(() => shell.Programs.Started.Count == 1);
    }

    [Fact]
    public void ALinkAsksAboutAnUpdateThatIsKnownAlready()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Release("0.8.188");
        shell.Start();
        Assert.Equal("Update 0.8.188 is ready", shell.Blade().Heading);

        shell.Model.Open(new LauncherRequest(LauncherRequestKind.Join, Session));
        shell.Until(() => shell.State.Question is not null || shell.Programs.Started.Count > 0);

        Assert.Empty(shell.Programs.Started);
        shell.Answer("Play without updating");
        shell.Until(() => shell.Programs.Started.Count == 1);
    }

    [Fact]
    public void ALinkDuringTheSetupOfTheEditorStartsTheGameAfterIt()
    {
        using var shell = new ShellFixture();
        shell.Release("0.8.188");
        shell.Start();
        shell.Until(() => shell.Checked(CheckList.Editor));
        TaskCompletionSource go = ShellFixture.Hold(shell, "example.test");
        shell.Press("Install", LauncherProduct.Editor);
        shell.Until(() => shell.Blade(LauncherProduct.Editor).Work?.Title == "Downloading game files");

        shell.Model.Open(new LauncherRequest(LauncherRequestKind.Join, Session));
        shell.Until(() => shell.State.Notice?.Text == "You join the session when this is done.");
        go.SetResult();
        shell.Until(() => shell.Blade(LauncherProduct.Editor).Work is null && shell.Programs.Started.Count > 0);

        Assert.Contains(Session, string.Join(" ", shell.Programs.Started.Single().ArgumentList.Append(shell.Programs.Started.Single().Arguments)), StringComparison.Ordinal);
    }

    [Fact]
    public void ALinkDuringTheRemovalOfTheGameDoesNotPromiseToJoin()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Start();
        using var go = new ManualResetEventSlim();
        bool asked = false;
        Row(shell, "Remove the game");
        shell.Until(() => shell.State.Question is not null);
        shell.EditorAsked = () => { asked = true; go.Wait(TimeSpan.FromSeconds(30)); };
        shell.Answer("Remove the game");
        shell.Until(() => asked);

        shell.Model.Open(new LauncherRequest(LauncherRequestKind.Join, Session));
        shell.Until(() => shell.Model.State.Notice is not null);
        shell.Ui.Quiet(0);
        Assert.Equal("OpenSCCT is being removed. Install it again to join the session from the website.", shell.State.Notice!.Text);
        go.Set();
        shell.Until(() => shell.Blade().Work is null && shell.State.Notice?.Text == "OpenSCCT was removed.");
        shell.Press(shell.State.Notice!.Dismiss);
        shell.Until(() => shell.State.Notice?.Text == "Install OpenSCCT to join the session from the website.");
        Assert.Empty(shell.Programs.Started);
    }

    [Fact]
    public void AMapThatComesWithTheGameFilesShowsItsProgress()
    {
        using var shell = new ShellFixture();
        shell.Release("0.8.188");
        shell.Start();
        // The first half comes, the rest later.
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ContentDownload map = shell.Content.Index().FindMap(A)!.Full!;
        shell.Before = async (url, cancel) =>
        {
            if (url != map.Url) return null;
            byte[] half = await shell.Content.Http.GetByteArrayAsync(url, cancel);
            var response = new HttpResponseMessage { Content = new StreamContent(new HalfThenWait(half, half.Length / 2, go.Task)) };
            response.Content.Headers.ContentLength = half.Length;
            return response;
        };
        shell.Press("Install");
        shell.Until(() => shell.Map(A).State == MapCardState.Working);
        shell.Until(() => { shell.Time.Advance(TimeSpan.FromSeconds(1)); return shell.Map(A).Progress > 0.3; });
        go.SetResult();
        shell.Until(() => shell.Blade().Heading == "Ready to play");
    }

    private sealed class HalfThenWait(byte[] data, int half, Task go) : MemoryStream(data)
    {
        public override async System.Threading.Tasks.ValueTask<int> ReadAsync(Memory<byte> buffer, System.Threading.CancellationToken cancellationToken = default)
        {
            if (Position >= half) await go.WaitAsync(cancellationToken);
            return Position >= half ? Read(buffer.Span) : Read(buffer.Span[..(int)Math.Min(buffer.Length, half - Position)]);
        }
    }
}
