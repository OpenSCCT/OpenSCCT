using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpenScct.Launcher.Shell;
using OpenScct.Launcher.UI;

namespace OpenScct.LauncherShots;

/// <summary>
/// Draws the launcher window in every state without showing it, saves the pictures under local/launcher-ui, and fails when
/// a text is cut off, controls overlap or the keyboard loses its place.
/// dotnet run --project tools/launcher-ui-shots [-- name part] [--checks] [--show] [--slide]
/// </summary>
internal static class Program
{
    /// <summary>Opens and closes blades in a real window, with and without the film, and prints how evenly the frames come.</summary>
    private static LauncherWindow SlideWindow()
    {
        var demo = new DemoLauncher(true) { Phase = Phase.Ready };
        demo.Refresh();
        var window = new LauncherWindow(demo, new AvaloniaPlatform());
        window.Opened += async (_, _) =>
        {
            await Task.Delay(3000);
            foreach (bool film in new[] { false, true, false, true })
            {
                demo.SetFilmPlaying(film);
                await Task.Delay(1500);
                var gaps = new List<double>();
                for (int i = 0; i < 12; i++)
                {
                    demo.SelectProduct(i % 2 == 0 ? LauncherProduct.Editor : LauncherProduct.Game);
                    long started = Stopwatch.GetTimestamp(), last = started;
                    while (Stopwatch.GetElapsedTime(started).TotalMilliseconds < 300)
                    {
                        var drawn = new TaskCompletionSource();
                        window.RequestAnimationFrame(_ => drawn.SetResult());
                        await drawn.Task;
                        long now = Stopwatch.GetTimestamp();
                        gaps.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
                        last = now;
                    }

                    await Task.Delay(300);
                }

                gaps.Sort();
                Console.WriteLine(FormattableString.Invariant($"film {(film ? "playing" : "paused "),-8} {gaps.Count / 12,3} frames a slide, {gaps.Average(),5:F1} ms apart, 95% {gaps[gaps.Count * 95 / 100],5:F1}, longest {gaps[^1],5:F1}"));
            }

            window.Close();
        };
        return window;
    }

    private static readonly (int Width, int Height)[] Sizes = [(1180, 740), (720, 480), (1920, 1080)];

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--show"))
        {
            var demo = new DemoLauncher(true) { Phase = Phase.Update };
            demo.Refresh();
            return AppBuilder.Configure(() => new LauncherApp(() => new LauncherWindow(demo, new AvaloniaPlatform()))).UsePlatformDetect().StartWithClassicDesktopLifetime([]);
        }

        if (args.Contains("--slide")) return AppBuilder.Configure(() => new LauncherApp(SlideWindow)).UsePlatformDetect().StartWithClassicDesktopLifetime([]);

        var clock = Stopwatch.StartNew();
        string? only = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
        string folder = Path.Combine(Root(), "local", "launcher-ui");
        Directory.CreateDirectory(folder);
        AppBuilder.Configure(() => new LauncherApp()).UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        Motion.Forced = true;
        PushButton.GuardMilliseconds = 0;

        var problems = new List<string>();
        var saving = new List<Task>();
        int count = 0;
        if (!args.Contains("--checks"))
        {
            foreach (Scene scene in Scene.All())
            {
                if (only is not null && !scene.Name.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
                foreach ((int width, int height) in scene.Sizes ?? Sizes)
                {
                    string name = $"{scene.Name}-{width}x{height}{(scene.Scale == 1 ? "" : $"@{scene.Scale * 100}")}";
                    LauncherWindow window = Open(scene.Launcher(), width, height, scene.Scale);
                    window.ReleaseFilm();
                    scene.After?.Invoke(window);
                    Settle(window);
                    problems.AddRange(Layout.Problems(window, scene.MayTrim || width < 1000).Select(p => $"{name}: {p}"));
                    WriteableBitmap? picture = window.CaptureRenderedFrame();
                    string path = Path.Combine(folder, name + ".png");
                    if (picture is null) problems.Add(name + ": no picture");
                    else saving.Add(Task.Run(() => { using (picture) picture.Save(path, new PngBitmapEncoderOptions()); }));
                    window.CloseNow();
                    count++;
                }
            }
        }

        if (only is null) problems.AddRange(Checks.Run());
        Task.WaitAll([.. saving]);
        foreach (string problem in problems) Console.WriteLine("PROBLEM " + problem);
        Console.WriteLine($"{count} pictures in {folder}, {problems.Count} problems, {clock.Elapsed.TotalSeconds:0.0} s");
        return problems.Count == 0 ? 0 : 1;
    }

    public static LauncherWindow Open(ILauncher launcher, double width, double height, double scale = 1)
    {
        var window = new LauncherWindow(launcher, new AvaloniaPlatform()) { Width = width, Height = height };
        window.Show();
        if (scale != 1) window.SetRenderScaling(scale);
        Settle(window);
        return window;
    }

    /// <summary>Runs the layout, the jobs and the picture loads until nothing waits any more.</summary>
    public static void Settle(Window window)
    {
        for (int i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (window is { IsVisible: true } && i is 1 or 3) Thread.Sleep((window as LauncherWindow)?.GetPage() == LauncherPage.Maps ? 40 : 1);
            for (int wait = 0; Picture.Waiting > 0 && wait < 200; wait++) { Thread.Sleep(5); Dispatcher.UIThread.RunJobs(); }
        }

        Dispatcher.UIThread.RunJobs();
    }

    internal static string Root()
    {
        for (DirectoryInfo? at = new(AppContext.BaseDirectory); at is not null; at = at.Parent)
            if (File.Exists(Path.Combine(at.FullName, "OpenSCCT.slnx"))) return at.FullName;
        throw new DirectoryNotFoundException("The repository was not found above " + AppContext.BaseDirectory);
    }
}
