using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Versioning;
using Xunit;

namespace OpenScct.Launcher.Tests;

public sealed class VersionStoreTests
{
    private static string Zip(TempDir dir, string version, bool wrap = false)
    {
        string path = dir.Combine($"OpenSCCT-{version}.zip");
        File.WriteAllBytes(path, Builds.GameZip(version, wrap));
        return path;
    }

    private static SemVersion V(string s) => SemVersion.Parse(s);

    [Fact]
    public void InstallsSideBySideAndSwitches()
    {
        using var dir = new TempDir();
        var layout = new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64);
        var store = new VersionStore(layout);

        store.InstallFromZip(Zip(dir, "0.1.0"), V("0.1.0"));
        Assert.Null(store.LoadManifest().Current);
        Assert.Equal(V("0.1.0"), store.Current());

        store.Activate(V("0.1.0"));
        store.InstallFromZip(Zip(dir, "0.2.0", wrap: true), V("0.2.0"));
        Assert.Equal(V("0.1.0"), store.Current());

        store.Activate(V("0.2.0"));
        Assert.Equal(V("0.2.0"), store.Current());
        Assert.Equal(V("0.1.0"), store.Previous());
        Assert.Equal("exe 0.2.0", File.ReadAllText(store.ExePath(V("0.2.0"))));
        Assert.Equal("exe 0.1.0", File.ReadAllText(store.ExePath(V("0.1.0"))));
    }

    /// <summary>Windows Firewall remembers a program by its path: every version has to start from the same one.</summary>
    [Fact]
    public void EveryVersionStartsFromTheSamePath()
    {
        using var dir = new TempDir();
        var layout = new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64);
        var store = new VersionStore(layout);
        string fixedPath = Path.Combine(layout.Versions, "current", "OpenSCCT.exe");
        foreach (string v in new[] { "0.1.0", "0.2.0", "0.3.0" })
        {
            store.InstallFromZip(Zip(dir, v), V(v));
            store.Activate(V(v));
            store.Prune([]);
            Assert.Equal(V(v), store.Current());
            Assert.Equal(fixedPath, store.ExePath(V(v)));
            Assert.Equal("exe " + v, File.ReadAllText(fixedPath));
            AssertOnlyCurrent(layout, v);
        }
    }

    /// <summary>
    /// versions\current holds the only build, and the numbered folder leads to it: released Editors build the game's path
    /// from the version in install.json.
    /// </summary>
    private static void AssertOnlyCurrent(LauncherLayout layout, string version)
    {
        string[] expected = OperatingSystem.IsWindows() ? [layout.VersionDir(version), layout.CurrentDir] : [layout.CurrentDir];
        Assert.Equal(expected, Directory.GetDirectories(layout.Versions).Order(StringComparer.Ordinal));
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(layout.CurrentDir, new DirectoryInfo(layout.VersionDir(version)).LinkTarget);
            Assert.Equal("exe " + version, File.ReadAllText(Path.Combine(layout.VersionDir(version), "OpenSCCT.exe")));
        }
    }

    [Fact]
    public void ReinstallingTheCurrentVersionReplacesItsLink()
    {
        using var dir = new TempDir();
        var layout = new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64);
        var store = new VersionStore(layout);
        store.InstallFromZip(Zip(dir, "0.1.0"), V("0.1.0"));
        store.Activate(V("0.1.0"));
        store.SetAside(V("0.1.0"));
        Assert.Null(store.Current());
        store.InstallFromZip(Zip(dir, "0.1.0"), V("0.1.0"));
        store.Activate(V("0.1.0"));
        store.Prune([]);
        AssertOnlyCurrent(layout, "0.1.0");
    }

    /// <summary>The Editor's Play starts the game through the link.</summary>
    [Fact]
    public void AProgramStartsThroughTheLinkAndTheResetLeavesNothing()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Junctions are Windows only.");
        using var dir = new TempDir();
        var layout = new LauncherLayout(dir.Combine("root with ünicode"), LauncherPlatform.WindowsX64);
        var store = new VersionStore(layout);
        store.InstallFromZip(Zip(dir, "0.1.0"), V("0.1.0"));
        store.Activate(V("0.1.0"));
        File.Copy(Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\where.exe"), store.ExePath(V("0.1.0")), overwrite: true);
        using (Process process = Process.Start(new ProcessStartInfo(Path.Combine(layout.VersionDir("0.1.0"), "OpenSCCT.exe"), "/?") { RedirectStandardOutput = true })!)
        {
            process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }

        Assert.Empty(InstallReset.Run(layout, null));
        Assert.False(Directory.Exists(layout.Versions));
    }

    [Fact]
    public void AnInstallFromAnOlderLauncherMovesOnce()
    {
        using var dir = new TempDir();
        var layout = new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64);
        Directory.CreateDirectory(layout.VersionDir("0.1.0"));
        File.WriteAllText(Path.Combine(layout.VersionDir("0.1.0"), "OpenSCCT.exe"), "exe 0.1.0");
        new InstallManifest { Current = "0.1.0" }.Save(layout.Manifest);

        var store = new VersionStore(layout);
        Assert.Equal(V("0.1.0"), store.Current());
        store.Settle();
        store.Settle();

        Assert.Equal(V("0.1.0"), store.Current());
        Assert.Equal("exe 0.1.0", File.ReadAllText(Path.Combine(layout.CurrentDir, "OpenSCCT.exe")));
        AssertOnlyCurrent(layout, "0.1.0");
    }

    /// <summary>A virus scanner or an open file refuses the rename: the update still starts, and moves the next time.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFileInUseDelaysTheMoveAndNotTheUpdate(bool newBuildLocked)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to rename a folder with an open file.");
        using var dir = new TempDir();
        var layout = new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64);
        var store = new VersionStore(layout);
        store.InstallFromZip(Zip(dir, "0.1.0"), V("0.1.0"));
        store.Activate(V("0.1.0"));
        store.InstallFromZip(Zip(dir, "0.2.0"), V("0.2.0"));
        using (new FileStream(store.ExePath(V(newBuildLocked ? "0.2.0" : "0.1.0")), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            store.Activate(V("0.2.0"));
            Assert.Equal(V("0.2.0"), store.Current());
            Assert.Equal("exe 0.2.0", File.ReadAllText(store.ExePath(V("0.2.0"))));
            Assert.Equal("exe 0.1.0", File.ReadAllText(store.ExePath(V("0.1.0"))));
        }

        store.Settle();
        store.Prune([]);
        Assert.Equal("exe 0.2.0", File.ReadAllText(Path.Combine(layout.CurrentDir, "OpenSCCT.exe")));
        AssertOnlyCurrent(layout, "0.2.0");
    }

    /// <summary>The PC goes off between the two renames, or before the manifest is written: one complete version is found and used.</summary>
    [Fact]
    public void AnInterruptedSwitchLeavesAVersionThatStarts()
    {
        using var dir = new TempDir();
        var layout = new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64);
        var store = new VersionStore(layout);
        store.InstallFromZip(Zip(dir, "0.1.0"), V("0.1.0"));
        store.Activate(V("0.1.0"));
        store.InstallFromZip(Zip(dir, "0.2.0"), V("0.2.0"));
        if (OperatingSystem.IsWindows())
        {
            Directory.Delete(layout.VersionDir("0.1.0")); // The link.
        }

        Directory.Move(layout.CurrentDir, layout.VersionDir("0.1.0"));

        Assert.Equal(V("0.1.0"), store.Current());
        Assert.Equal("exe 0.1.0", File.ReadAllText(store.ExePath(V("0.1.0"))));
        store.Activate(V("0.2.0"));
        Assert.Equal("exe 0.2.0", File.ReadAllText(Path.Combine(layout.CurrentDir, "OpenSCCT.exe")));
    }

    [Fact]
    public void AFixedFolderWithoutItsVersionIsReplaced()
    {
        using var dir = new TempDir();
        var layout = new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64);
        Directory.CreateDirectory(layout.CurrentDir);
        File.WriteAllText(Path.Combine(layout.CurrentDir, "OpenSCCT.exe"), "unknown");
        var store = new VersionStore(layout);
        Assert.Null(store.Current());
        store.InstallFromZip(Zip(dir, "0.1.0"), V("0.1.0"));
        store.Activate(V("0.1.0"));
        store.Prune([]);
        Assert.Equal("exe 0.1.0", File.ReadAllText(Path.Combine(layout.CurrentDir, "OpenSCCT.exe")));
        AssertOnlyCurrent(layout, "0.1.0");
    }

    [Fact]
    public void LinuxKeepsAFolderPerVersion()
    {
        using var dir = new TempDir();
        var layout = new LauncherLayout(dir.Combine("root"), LauncherPlatform.LinuxX64);
        Directory.CreateDirectory(layout.VersionDir("0.1.0"));
        File.WriteAllText(Path.Combine(layout.VersionDir("0.1.0"), "OpenSCCT.x86_64"), "game");
        var store = new VersionStore(layout);
        store.Activate(V("0.1.0"));
        Assert.Equal(layout.VersionDir("0.1.0"), store.DirOf(V("0.1.0")));
        Assert.False(Directory.Exists(layout.CurrentDir));
    }

    [Fact]
    public void RollbackSwapsCurrentAndPrevious()
    {
        using var dir = new TempDir();
        var store = new VersionStore(new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64));
        store.InstallFromZip(Zip(dir, "0.1.0"), V("0.1.0"));
        store.Activate(V("0.1.0"));
        store.InstallFromZip(Zip(dir, "0.2.0"), V("0.2.0"));
        store.Activate(V("0.2.0"));

        Assert.True(store.Rollback());
        Assert.Equal(V("0.1.0"), store.Current());
        Assert.Equal(V("0.2.0"), store.Previous());
    }

    [Fact]
    public void RollbackWithoutPreviousDoesNothing()
    {
        using var dir = new TempDir();
        var store = new VersionStore(new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64));
        store.InstallFromZip(Zip(dir, "0.1.0"), V("0.1.0"));
        store.Activate(V("0.1.0"));
        Assert.False(store.Rollback());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PruneKeepsThePreviousVersionOnlyForARollback(bool keepPrevious)
    {
        using var dir = new TempDir();
        var layout = new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64);
        var store = new VersionStore(layout, keepPrevious: keepPrevious);
        foreach (string v in new[] { "0.1.0", "0.2.0", "0.3.0", "0.4.0" })
        {
            store.InstallFromZip(Zip(dir, v), V(v));
            store.Activate(V(v));
        }

        Directory.CreateDirectory(Path.Combine(layout.Versions, ".staging-0.5.0-deadbeef"));
        store.Prune([layout.VersionDir("0.1.0")]);

        Assert.True(store.IsInstalled(V("0.4.0")));
        Assert.Equal(keepPrevious, store.IsInstalled(V("0.3.0")));
        Assert.True(store.IsInstalled(V("0.1.0")));
        Assert.False(store.IsInstalled(V("0.2.0")));
        Assert.False(Directory.Exists(Path.Combine(layout.Versions, ".staging-0.5.0-deadbeef")));
    }

    [Fact]
    public void PruneKeepsAVersionThatWaitsForTheGameToClose()
    {
        using var dir = new TempDir();
        var store = new VersionStore(new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64));
        store.InstallFromZip(Zip(dir, "0.1.0"), V("0.1.0"));
        store.Activate(V("0.1.0"));
        store.InstallFromZip(Zip(dir, "0.2.0"), V("0.2.0"));
        store.MarkPending(V("0.2.0"));

        store.Prune([]);

        Assert.Equal(V("0.1.0"), store.Current());
        Assert.Equal(V("0.2.0"), store.Pending());
    }

    [Fact]
    public void ZipWithoutTheGameIsRejectedAndLeavesNothing()
    {
        using var dir = new TempDir();
        var layout = new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64);
        var store = new VersionStore(layout);
        string bad = dir.Combine("bad.zip");
        using (var zip = System.IO.Compression.ZipFile.Open(bad, System.IO.Compression.ZipArchiveMode.Create))
        {
            zip.CreateEntry("readme.txt");
        }

        Assert.Throws<InvalidDataException>(() => store.InstallFromZip(bad, V("0.9.0")));
        Assert.Empty(Directory.GetDirectories(layout.Versions));
    }

    [Fact]
    public void ActivateRefusesAMissingVersion()
    {
        using var dir = new TempDir();
        var store = new VersionStore(new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64));
        Assert.Throws<InvalidOperationException>(() => store.Activate(V("1.0.0")));
    }

    [Fact]
    public void PendingIsClearedByActivate()
    {
        using var dir = new TempDir();
        var store = new VersionStore(new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64));
        store.InstallFromZip(Zip(dir, "0.1.0"), V("0.1.0"));
        store.Activate(V("0.1.0"));
        store.InstallFromZip(Zip(dir, "0.2.0"), V("0.2.0"));
        store.MarkPending(V("0.2.0"));
        Assert.Equal(V("0.2.0"), store.Pending());

        store.Activate(V("0.2.0"));
        Assert.Null(store.Pending());
    }

    [Fact]
    public void AnyMissingProgramFileIsDamageAndAChangedOneIsNot()
    {
        using var dir = new TempDir();
        var layout = new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64);
        var store = new VersionStore(layout);
        SemVersion version = SemVersion.Parse("0.2.0");
        string staging = store.NewStagingDir(version), data = Path.Combine(staging, "data_OpenScctGame_windows_x86_64");
        Directory.CreateDirectory(data);
        foreach (string file in new[] { "OpenSCCT.exe", "OpenSCCT.pck", "openscct-build.json", "phonon.dll", "readme.txt" }) File.WriteAllText(Path.Combine(staging, file), "x");
        foreach (string file in new[] { "OpenScct.Game.dll", "GodotSharp.dll" }) File.WriteAllText(Path.Combine(data, file), "x");
        store.CommitStaging(staging, version);
        store.Activate(version);
        Assert.False(store.IsDamaged(version));

        string folder = store.DirOf(version);
        File.Delete(Path.Combine(folder, "readme.txt"));
        File.WriteAllText(Path.Combine(folder, "phonon.dll"), "another");
        Assert.False(store.IsDamaged(version));
        File.Delete(Path.Combine(folder, "data_OpenScctGame_windows_x86_64", "GodotSharp.dll"));
        Assert.True(store.IsDamaged(version));
    }

    /// <summary>A build as an older launcher leaves it: without a record of its files. The list beside its program is a real one, shortened.</summary>
    private static (VersionStore Store, SemVersion Version, string Data) OldInstall(TempDir dir, string? list = null)
    {
        var store = new VersionStore(new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64));
        SemVersion version = SemVersion.Parse("0.2.0");
        string staging = store.NewStagingDir(version), data = Path.Combine(staging, "data_OpenScctGame_windows_x86_64");
        Directory.CreateDirectory(data);
        foreach (string file in new[] { "OpenSCCT.exe", "OpenSCCT.pck", "openscct-build.json" }) File.WriteAllText(Path.Combine(staging, file), "x");
        foreach (string file in new[] { "OpenScct.Game.dll", "OpenScctGame.dll", "GodotSharp.dll", "System.Private.CoreLib.dll", "coreclr.dll", "createdump.exe", "mscordaccore_amd64_amd64_11.0.126.57004.dll" })
            File.WriteAllText(Path.Combine(data, file), "x");
        File.WriteAllText(Path.Combine(data, "OpenScctGame.deps.json"), list ?? """
            {
              "runtimeTarget": { "name": ".NETCoreApp,Version=v11.0/win-x64", "signature": "" },
              "targets": {
                ".NETCoreApp,Version=v11.0": { "Elsewhere/1.0.0": { "runtime": { "lib/net11.0/Elsewhere.dll": {} } } },
                ".NETCoreApp,Version=v11.0/win-x64": {
                  "OpenScctGame/0.2.0": { "dependencies": { "GodotSharp": "4.7.2" }, "runtime": { "OpenScctGame.dll": {} } },
                  "runtimepack.Microsoft.NETCore.App.Runtime.win-x64/11.0.1": {
                    "runtime": { "System.Private.CoreLib.dll": { "assemblyVersion": "11.0.0.0" } },
                    "native": { "coreclr.dll": {}, "createdump.exe": {}, "mscordaccore_amd64_amd64_11.0.126.57004.dll": {} }
                  },
                  "GodotSharp/4.7.2": { "runtime": { "lib/net8.0/GodotSharp.dll": {} }, "resources": { "lib/net8.0/de/GodotSharp.resources.dll": { "locale": "de" } } },
                  "OpenScct.Game/0.2.0": { "runtime": { "OpenScct.Game.dll": {} } }
                }
              }
            }
            """);
        store.CommitStaging(staging, version);
        store.Activate(version);
        string folder = store.DirOf(version);
        File.Delete(Path.Combine(folder, ".openscct-files"));
        return (store, version, Path.Combine(folder, "data_OpenScctGame_windows_x86_64"));
    }

    [Theory]
    [InlineData("GodotSharp.dll")]
    [InlineData("OpenScctGame.dll")]
    [InlineData("System.Private.CoreLib.dll")]
    [InlineData("coreclr.dll")]
    public void AnInstallOfAnOlderLauncherIsCheckedByTheListOfTheBuild(string lost)
    {
        using var dir = new TempDir();
        (VersionStore store, SemVersion version, string data) = OldInstall(dir);
        Assert.False(store.IsDamaged(version));

        File.Delete(Path.Combine(data, lost));
        Assert.True(store.IsDamaged(version));
    }

    [Theory]
    [InlineData("createdump.exe")]
    [InlineData("mscordaccore_amd64_amd64_11.0.126.57004.dll")]
    public void AFileTheGameStartsWithoutIsNoDamage(string lost)
    {
        using var dir = new TempDir();
        (VersionStore store, SemVersion version, string data) = OldInstall(dir);
        File.Delete(Path.Combine(data, lost));
        // The letters of a name count for nothing.
        File.Move(Path.Combine(data, "GodotSharp.dll"), Path.Combine(data, "x"));
        File.Move(Path.Combine(data, "x"), Path.Combine(data, "godotsharp.DLL"));
        Assert.False(store.IsDamaged(version));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{ \"targets\": 3 }")]
    [InlineData("{ \"runtimeTarget\": { \"name\": \"other\" }, \"targets\": { \"one\": {} } }")]
    [InlineData("{ \"runtimeTarget\": { \"name\": \"one\" }, \"targets\": { \"one\": { \"a\": { \"runtime\": [] }, \"b\": 1 } } }")]
    public void AListOfTheBuildThatMakesNoSenseIsNoDamage(string list)
    {
        using var dir = new TempDir();
        (VersionStore store, SemVersion version, _) = OldInstall(dir, list);
        Assert.False(store.IsDamaged(version));
    }

    [Fact]
    public void VersionDirOfMapsAnExeToItsFolder()
    {
        using var dir = new TempDir();
        var layout = new LauncherLayout(dir.Combine("root"), LauncherPlatform.WindowsX64);
        var store = new VersionStore(layout);
        Assert.Equal(layout.VersionDir("0.2.0"), store.VersionDirOf(Path.Combine(layout.VersionDir("0.2.0"), "OpenSCCT.exe")));
        Assert.Null(store.VersionDirOf(dir.Combine("elsewhere", "OpenSCCT.exe")));

        // The system names the real path of a program, also when the launcher's folder is reached through a link.
        if (!OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(dir.Combine("real", "versions"));
        Junction.Create(dir.Combine("link"), dir.Combine("real"));
        var linked = new LauncherLayout(dir.Combine("link"), LauncherPlatform.WindowsX64);
        Assert.Equal(linked.VersionDir("0.2.0"), new VersionStore(linked).VersionDirOf(dir.Combine("real", "versions", "0.2.0", "OpenSCCT.exe")));
    }

    [Fact]
    public void SafeDeleteRefusesPathsOutsideTheRoot()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.Combine("root"));
        Directory.CreateDirectory(dir.Combine("userdata"));
        Assert.Throws<InvalidOperationException>(() => SafeDelete.Tree(dir.Combine("userdata"), dir.Combine("root")));
        Assert.Throws<InvalidOperationException>(() => SafeDelete.Tree(dir.Combine("root"), dir.Combine("root")));
        Assert.True(Directory.Exists(dir.Combine("userdata")));
    }

    [Fact]
    public void ManifestWriteIsAtomicAndReadable()
    {
        using var dir = new TempDir();
        string path = dir.Combine("install.json");
        new InstallManifest { Current = "0.2.0", Previous = "0.1.0" }.Save(path);
        InstallManifest read = InstallManifest.Load(path);
        Assert.Equal("0.2.0", read.Current);
        Assert.Equal("0.1.0", read.Previous);
        Assert.Single(Directory.GetFiles(dir.Path));
    }
}
