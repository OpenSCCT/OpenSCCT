using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Launch;
using OpenScct.Launcher.Shell;
using OpenScct.Maps;

namespace OpenScct.Launcher.Linux;

/// <summary>
/// Installs, updates and removes through the real launcher logic without a window, against fixtures in a temporary
/// folder. It shows that the native build works on a distribution. The rules themselves have their own tests.
/// </summary>
internal static class LauncherSmoke
{
    public static int Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "openscct-launcher-smoke-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var loop = new Loop();
            SynchronizationContext.SetSynchronizationContext(loop);
            using var server = new FixtureServer();
            using var http = new HttpClient(server);
            Walk(loop, server, http, new LauncherLayout(root, LauncherPlatform.LinuxX64));
            Console.WriteLine("Launcher smoke passed: install, execute permission, one more map, update, going back, offline start, settings.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Launcher smoke failed: " + ex);
            return 1;
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static void Walk(Loop loop, FixtureServer server, HttpClient http, LauncherLayout layout)
    {
        var store = new VersionStore(layout, keepPrevious: true);
        using (LauncherModel model = Create(loop, http, layout))
        {
            BladeState Game() => model.State.Blades.Single(b => b.Product == LauncherProduct.Game);
            Require(model.State.Blades.All(b => b.Product == LauncherProduct.Game), "Linux offers only the game at first.");
            loop.Until(() => Game() is { Main.Text: "Install", Detail: "Version 1.0.0" }, "The release list was not read.");
            SeedGameFiles(layout.Content);
            Game().Main.Run();
            loop.Until(() => Game() is { Work: null, Main.Text: "Play" }, "The game was not installed.", () => Describe(model));
            string exe = store.ExePath(store.Current()!);
            Require(Path.GetFileName(exe) == "OpenSCCT.x86_64", "Linux must never start the Windows program.");
            if (OperatingSystem.IsLinux()) Require((File.GetUnixFileMode(exe) & UnixFileMode.UserExecute) != 0, "The game has no permission to run.");

            model.ShowPage(LauncherPage.Maps);
            loop.Until(() => model.State.Maps.Cards.Any(c => c.Code == "SmokeExtra"), "The map list was not read.");
            Require(model.State.Maps.Cards.All(c => c.Code != "AQU03"), "A map of the base game is not one more map.");
            MapCard Map() => model.State.Maps.Cards.Single(c => c.Code == "SmokeExtra");
            Map().Main.Run();
            loop.Until(() => Map().State == MapCardState.Installed, "The map was not downloaded.", () => Describe(model));

            model.Open(new LauncherRequest(LauncherRequestKind.Map, "Unreviewed"));
            loop.Until(() => model.State.Maps.Highlight == "Unreviewed", "A map link did not find its map.");

            server.Version = "1.1.0";
            Row<ActionRow>(model, "Check for updates now").Action.Run();
            loop.Until(() => Game().Main.Text == "Update", "The new version was not offered.", () => Describe(model));
            Game().Main.Run();
            loop.Until(() => Game() is { Work: null, Main.Text: "Play" } && store.Current()?.ToString() == "1.1.0", "The game was not updated.", () => Describe(model));
            Row<ActionRow>(model, "Use the version before").Action.Run();
            Answer(loop, model);
            loop.Until(() => store.Current()?.ToString() == "1.0.0", "The version before did not come back.", () => Describe(model));
            model.SetFilmPlaying(false);
            loop.Until(model.RequestClose, "The launcher did not close.");
        }

        server.Offline = true;
        using LauncherModel again = Create(loop, http, layout);
        loop.Until(() => again.State.Blades[0].Links.Append(again.State.Blades[0].Main).Any(a => a.Enabled && a.Text.StartsWith("Play", StringComparison.Ordinal)),
            "An installed game must start without a connection.", () => Describe(again));
        Require(!again.State.FilmPlaying, "The settings did not survive a restart.");
    }

    private static LauncherModel Create(Loop loop, HttpClient http, LauncherLayout layout)
    {
        var model = new LauncherModel(new LauncherHost
        {
            Layout = layout, Http = http, Version = "1.0.0", GameUserData = Path.Combine(layout.Root, "user"), FindSteam = () => null,
        }, loop);
        model.Start();
        return model;
    }

    private static T Row<T>(LauncherModel model, string name) where T : SettingRow =>
        model.State.Settings.SelectMany(s => s.Rows).OfType<T>().Single(r => r.Name == name);

    /// <summary>Gives the first answer if the launcher asks.</summary>
    private static void Answer(Loop loop, LauncherModel model)
    {
        loop.For(TimeSpan.FromMilliseconds(200));
        model.State.Question?.Answers[0].Run();
    }

    private static string Describe(LauncherModel model)
    {
        BladeState game = model.State.Blades[0];
        return $"{game.Heading}. {game.Detail}. Button: {game.Main.Text}. Notice: {model.State.Notice?.Text}";
    }

    /// <summary>Stands in for the game files a real install downloads.</summary>
    private static void SeedGameFiles(string content)
    {
        string build = Guid.NewGuid().ToString("N");
        foreach (string relative in SteamContentInstall.RequiredFiles())
        {
            string path = Path.Combine(content, SteamContentInstall.BuildsDirectory, build, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "fixture");
        }

        File.WriteAllText(Path.Combine(content, SteamContentInstall.PointerFile), JsonSerializer.Serialize(new { format = SteamContentInstall.Format, build }));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    /// <summary>A UI thread without a UI: it runs what the launcher posts, one after another.</summary>
    private sealed class Loop : SynchronizationContext, ILauncherPlatform, IDisposable
    {
        private readonly BlockingCollection<Action> _work = [];

        public bool IsWindows => false;

        public override void Post(SendOrPostCallback d, object? state) => Post(() => d(state));

        public void Post(Action action)
        {
            try { _work.Add(action); }
            catch (ObjectDisposedException) { /* The smoke is over. */ }
        }

        public void Until(Func<bool> done, string problem, Func<string>? describe = null)
        {
            var clock = Stopwatch.StartNew();
            while (!done())
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException(problem + " " + describe?.Invoke());
                if (_work.TryTake(out Action? action, 50)) action();
            }
        }

        public void For(TimeSpan time)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < time) if (_work.TryTake(out Action? action, 20)) action();
        }

        public Task<string?> PickFolderAsync(string title, string? start) => Task.FromResult<string?>(null);

        public Task<string?> PickFileAsync(string title, FileKind kind) => Task.FromResult<string?>(null);

        public void OpenLink(string url) { }

        public void OpenFolder(string path) { }

        public IReadOnlyList<string> Monitors() => [];

        public void BringToFront() { }

        public void Minimise() { }

        public void Close() { }

        public void Restart(string executable) { }

        public void Dispose() => _work.Dispose();
    }
}
