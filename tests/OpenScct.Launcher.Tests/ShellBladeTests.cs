using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.Ps2;
using OpenScct.Launcher.Retail;
using OpenScct.Launcher.Shell;
using OpenScct.Launcher.Update;
using OpenScct.Launcher.Versioning;
using Xunit;

namespace OpenScct.Launcher.Tests;

/// <summary>Every state of every blade: what it says, and which buttons it has. A button is run to see that it does what it says.</summary>
public sealed class ShellBladeTests
{
    private const long Mb = 1_000_000;
    private static readonly SemVersion Old = SemVersion.Parse("0.8.170"), New = SemVersion.Parse("0.8.188");
    private static readonly GameFilesStatus Ready = new(GameFilesSource.GitHub, "root", null, null, null, null), Missing = new(GameFilesSource.None, null, null, null, null, null);
    private readonly List<string> _ran = [];

    private Action Ran(string name) => () => _ran.Add(name);

    private GameActions Game => new(Ran("install"), Ran("files"), Ran("play"), Ran("old"), Ran("show"), Ran("check"), Ran("maps"), Ran("news"));
    private EditorActions Editor => new(Ran("install"), Ran("finish"), Ran("open"), Ran("old"), Ran("show"), Ran("check"), Ran("news"));
    private UnrealActions Unreal => new(Ran("install"), Ran("build"), Ran("play"), Ran("old"), Ran("show"), Ran("check"), Ran("news"));

    private static GameFacts Installed => new(Old, null, false, Ready, null, Old, null, null, false, 0);

    private static readonly Situation Free = new();

    /// <summary>Checks the heading, the yellow button with what it runs, and the buttons beside it that are not always there.</summary>
    private void Is(BladeState blade, string heading, string button, string runs, params string[] beside)
    {
        Assert.Equal((heading, button), (blade.Heading, blade.Main.Text));
        Assert.True(blade.Main.Enabled);
        blade.Main.Run();
        Assert.Equal(runs, _ran[^1]);
        Assert.Equal(beside, blade.Links.Select(l => l.Text).Where(t => t is not ("Maps" or "What’s new")));
    }

    public static TheoryData<string, string, string, string, string> GameStates() => new()
    {
        { "new", "OpenSCCT isn’t installed", "Install", "install", "" },
        { "no-release", "OpenSCCT isn’t installed", "Check again", "check", "" },
        { "ready", "Ready to play", "Play", "play", "" },
        { "update", "Update 0.8.188 is ready", "Update", "install", "Play without updating" },
        { "update-without-files", "Update 0.8.188 is ready", "Update", "install", "" },
        { "update-too-old", "Update 0.8.188 is ready", "Update", "install", "" },
        { "too-old", "OpenSCCT has to be updated", "Check again", "check", "" },
        { "no-files", "The game files are missing", "Download", "files", "" },
        { "part-files", "The game files are not complete", "Resume", "files", "" },
        { "file-update", "New game files are ready", "Update", "files", "Play without updating" },
        { "part-file-update", "New game files are ready", "Resume", "files", "Play without updating" },
        { "pending", "Ready to play", "Play", "play", "" },
        { "damaged", "OpenSCCT needs repair", "Repair", "install", "" },
        { "damaged-files", "OpenSCCT needs repair", "Repair", "install", "" },
        { "join", "Ready to join", "Join", "play", "" },
        { "join-update", "Update 0.8.188 is ready", "Update", "install", "Join without updating" },
    };

    [Theory]
    [MemberData(nameof(GameStates))]
    public void EveryStateOfTheGameHasItsButtons(string state, string heading, string button, string runs, string beside)
    {
        var part = new UnfinishedGameFiles(3, 13, ["x"], 40 * Mb);
        var files = new GameFilesUpdate(["Characters"], 12 * Mb);
        GameFacts facts = state switch
        {
            "new" => Installed with { Installed = null, Files = Missing, Newest = New },
            "no-release" => Installed with { Installed = null, Files = Missing, Newest = null, Nothing = "No release yet." },
            "update" => Installed with { Update = New, Size = new UpdateSize(48 * Mb, 0) },
            "update-without-files" => Installed with { Update = New, Files = Missing },
            "update-too-old" => Installed with { Installed = SemVersion.Parse("0.8.100"), Update = New },
            "too-old" => Installed with { Installed = SemVersion.Parse("0.8.100") },
            "no-files" => Installed with { Files = Missing },
            "part-files" => Installed with { Files = Missing with { Unfinished = part } },
            "file-update" => Installed with { Files = Ready with { Update = files } },
            "part-file-update" => Installed with { Files = Ready with { Update = files, Unfinished = part } },
            "pending" => Installed with { Pending = New },
            "damaged" => Installed with { Installed = null, Damaged = true },
            "damaged-files" => Installed with { Damaged = true, Pending = New },
            "join" => Installed with { Joining = true },
            "join-update" => Installed with { Joining = true, Update = New },
            _ => Installed,
        };

        BladeState blade = GameBlade.Create(facts, Free, Game);

        Is(blade, heading, button, runs, beside.Length == 0 ? [] : [beside]);
        Assert.Equal(button is "Play" or "Join" ? ActionIcon.Play : ActionIcon.None, blade.Main.Icon);
        Assert.Contains(blade.Links, l => l.Text == "Maps");
        Assert.Contains(blade.Links, l => l.Text == "What’s new");
        Assert.Equal(state.StartsWith("damaged", StringComparison.Ordinal) || state == "too-old" ? Severity.Warning : Severity.Info, blade.Severity);
    }

    [Fact]
    public void AnUpdateSaysHowMuchItDownloadsAndWhatIsAlreadyHere()
    {
        string Detail(UpdateSize? size) => GameBlade.Create(Installed with { Update = New, Size = size }, Free, Game).Detail;

        Assert.Equal("Version 0.8.170 is installed", Detail(null));
        Assert.Equal("48 MB to download", Detail(new UpdateSize(48 * Mb, 0)));
        Assert.Equal("23 of 48 MB is already here", Detail(new UpdateSize(48 * Mb, 23 * Mb)));
        Assert.Equal("Version 0.8.170 is installed", Detail(new UpdateSize(0, 0)));
    }

    [Fact]
    public void AVersionWithoutABuildForThisSystemIsNamedAndNotOffered()
    {
        BladeState blade = GameBlade.Create(Installed with { WithoutBuild = New }, Free, Game);

        Assert.Equal(("Play", "Version 0.8.170. Version 0.8.188 is not out for this system yet."), (blade.Main.Text, blade.Detail));
    }

    [Fact]
    public void ARunningGameIsShownAndNeverStartedTwice()
    {
        var running = Free with { Running = true };

        BladeState plain = GameBlade.Create(Installed, running, Game);
        Is(plain, "OpenSCCT is running", "Show game", "show");
        Assert.True(plain.Running);
        Assert.Equal("Update 0.8.188 starts after you close it", GameBlade.Create(Installed with { Pending = New }, running, Game).Detail);
        Assert.Equal("Updates wait until you close it", GameBlade.Create(Installed with { Update = New }, running, Game).Detail);
        Is(GameBlade.Create(Installed with { Joining = true }, running, Game), "OpenSCCT is running", "Show game", "show", "Join");
        Is(EditorBlade.Create(new EditorFacts(Old, false, false, false, null, null, null), running, Editor), "OpenSCCT Editor is running", "Show Editor", "show");
        Is(UnrealBlade.Create(new UnrealFacts(Old, New, false, true, true, null, null, null), running, Unreal), "OpenSCCT Unreal is running", "Show game", "show");
    }

    [Fact]
    public void AFailedCheckLeavesPlayAloneAndIsNamed()
    {
        BladeState blade = GameBlade.Create(Installed, Free with { CheckProblem = "GitHub could not be reached." }, Game);

        Assert.True(blade.Main.Enabled);
        Assert.Equal("Play", blade.Main.Text);
        Assert.Equal("Version 0.8.170. GitHub could not be reached.", blade.Detail);
        BladeState checking = GameBlade.Create(Installed, Free with { Checking = true }, Game);
        Assert.Equal(("Play", true), (checking.Main.Text, checking.Main.Enabled));
        Assert.Null(checking.Work);
    }

    [Fact]
    public void AButtonThatHasToWaitSaysWhy()
    {
        var busy = Free with { Busy = "The Editor is being updated.", BusyPlay = null };

        BladeState update = GameBlade.Create(Installed with { Update = New }, busy, Game);
        Assert.False(update.Main.Enabled);
        Assert.Equal("The Editor is being updated.", update.Detail);
        Assert.True(update.Links.Single(l => l.Text == "Play without updating").Enabled);
        Assert.True(GameBlade.Create(Installed, busy, Game).Main.Enabled);
        BladeState play = GameBlade.Create(Installed, Free with { Busy = "x.", BusyPlay = "A map is being removed." }, Game);
        Assert.Equal((false, "A map is being removed."), (play.Main.Enabled, play.Detail));
    }

    [Fact]
    public void AFailureOffersTheSameThingAgainAndTheInstalledVersion()
    {
        var failure = new Failure("The download stopped", "The connection was lost. 23 of 48 MB is kept.", "Download stopped", new UiAction("Resume", Ran("retry")));

        BladeState blade = GameBlade.Create(Installed with { Update = New }, Free with { Failure = failure }, Game);

        Is(blade, "The download stopped", "Resume", "retry", "Play without updating");
        Assert.Equal((Severity.Error, "Download stopped"), (blade.Severity, blade.ShortStatus));
    }

    public static TheoryData<string, string, string, string, string> EditorStates() => new()
    {
        { "new", "Not installed", "Install", "install", "" },
        { "no-release", "Not installed", "Check again", "check", "" },
        { "ready", "Ready to open", "Open", "open", "" },
        { "update", "Update 0.8.188 is ready", "Update", "install", "Open without updating" },
        { "missing", "The Editor needs the game", "Install", "install", "" },
        { "update-missing", "Update 0.8.188 is ready", "Update", "install", "" },
        { "interrupted", "An update was interrupted", "Finish update", "finish", "" },
        { "damaged", "The Editor needs repair", "Repair", "install", "" },
    };

    [Theory]
    [MemberData(nameof(EditorStates))]
    public void EveryStateOfTheEditorHasItsButtons(string state, string heading, string button, string runs, string beside)
    {
        var facts = new EditorFacts(Old, false, false, false, null, New, null);
        facts = state switch
        {
            "new" => facts with { Installed = null },
            "no-release" => facts with { Installed = null, Newest = null, Nothing = "No release yet." },
            "update" => facts with { Update = New },
            "missing" => facts with { Missing = true },
            "update-missing" => facts with { Update = New, Missing = true },
            "interrupted" => facts with { Interrupted = true, Update = New },
            "damaged" => facts with { Installed = null, Damaged = true },
            _ => facts,
        };

        Is(EditorBlade.Create(facts, Free, Editor), heading, button, runs, beside.Length == 0 ? [] : [beside]);
    }

    public static TheoryData<string, string, string, string, string> UnrealStates() => new()
    {
        { "new", "Not installed", "Install", "install", "" },
        { "no-release", "Not installed", "Check again", "check", "" },
        { "ready", "Ready to play", "Play", "play", "" },
        { "update", "Update 0.8.188 is ready", "Update", "install", "Play without updating" },
        { "no-files", "The game files are missing", "Build", "build", "" },
        { "no-source", "The game files are missing", "Choose folder", "build", "" },
        { "pending", "Ready to play", "Play", "play", "" },
        { "damaged", "OpenSCCT Unreal needs repair", "Repair", "install", "" },
    };

    [Theory]
    [MemberData(nameof(UnrealStates))]
    public void EveryStateOfTheUnrealBuildHasItsButtons(string state, string heading, string button, string runs, string beside)
    {
        var facts = new UnrealFacts(Old, null, false, true, true, null, New, null);
        facts = state switch
        {
            "new" => facts with { Installed = null, FilesReady = false },
            "no-release" => facts with { Installed = null, Newest = null, Nothing = "No release yet." },
            "update" => facts with { Update = New },
            "no-files" => facts with { FilesReady = false },
            "no-source" => facts with { FilesReady = false, HasSource = false },
            "pending" => facts with { Pending = New },
            "damaged" => facts with { Damaged = true },
            _ => facts,
        };

        Is(UnrealBlade.Create(facts, Free, Unreal), heading, button, runs, beside.Length == 0 ? [] : [beside]);
    }

    [Theory]
    [InlineData("steam", "Found in Steam", "Play Versus", "versus", "Play campaign")]
    [InlineData("folder", "Ready to play", "Play Versus", "versus", "Play campaign")]
    [InlineData("none", "Not found", "Choose folder", "folder", "")]
    [InlineData("mod", "Modded copy", "Play Versus", "versus", "Play campaign")]
    [InlineData("mod-gone", "The modded copy is missing", "Choose folder", "mod", "Use the original")]
    [InlineData("campaign", "Found in Steam", "Play campaign", "campaign", "")]
    public void EveryStateOfTheOriginalPcGameHasItsButtons(string state, string heading, string button, string runs, string beside)
    {
        var copy = new RetailInstallation(Path.GetTempPath(), "x.exe", true, false, "c.exe");
        var mod = copy with { Folder = Path.Combine(Path.GetTempPath(), "mod") };
        var act = new RetailActions(Ran("versus"), Ran("campaign"), Ran("folder"), Ran("mod"), Ran("original"), Ran("show"));
        RetailState retail = state switch
        {
            "none" => new(null, null, null, null, null),
            "folder" => new(copy, copy, copy, null, null),
            "mod" => new(copy, copy, mod, mod, null) { Steam = copy },
            "mod-gone" => new(copy, copy, null, null, null) { Steam = copy },
            _ => new(copy, copy, copy, null, null) { Steam = copy },
        };

        BladeState blade = RetailBlade.Create(retail, state.StartsWith("mod", StringComparison.Ordinal), versus: state != "campaign" && retail.Versus is not null, campaign: retail.Base is not null, Free, act);

        Is(blade, heading, button, runs, beside.Length == 0 ? [] : [beside]);
    }

    [Fact]
    public void EveryStateOfTheOriginalPs2GameHasItsButtons()
    {
        using var dir = new TempDir();
        string disc = dir.Combine("disc.iso"), emulator = dir.Combine("pcsx2.exe"), gone = dir.Combine("gone.iso");
        File.WriteAllText(disc, "disc");
        File.WriteAllText(emulator, "exe");
        var act = new Ps2Actions(Ran("disc"), Ran("emulator"), Ran("mod"), Ran("original"), Ran("play"), Ran("show"));
        BladeState Blade(Ps2Edition ps2) => Ps2Blade.Create(ps2, Free, act);

        Is(Blade(new Ps2Edition()), "No disc chosen", "Choose disc", "disc");
        Is(Blade(new Ps2Edition(gone)), "The disc image is missing", "Choose disc", "disc");
        Is(Blade(new Ps2Edition(disc)), "PCSX2 isn’t chosen", "Choose PCSX2", "emulator");
        Is(Blade(new Ps2Edition(disc, gone)), "PCSX2 is missing", "Choose PCSX2", "emulator");
        Is(Blade(new Ps2Edition(disc, emulator, gone)), "The patched disc is missing", "Choose disc", "mod", "Use the original disc");
        Is(Blade(new Ps2Edition(disc, emulator)), "Ready to play", "Play", "play");
        Is(Ps2Blade.Create(new Ps2Edition(disc, emulator), Free with { Running = true }, act), "Chaos Theory PS2 is running", "Show game", "show");
    }
}
