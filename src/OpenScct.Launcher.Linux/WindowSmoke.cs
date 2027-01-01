using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Shell;
using OpenScct.Launcher.UI;

namespace OpenScct.Launcher.Linux;

/// <summary>
/// Opens the real window on this desktop, turns to every page in a wide and a narrow window and ends. Set
/// OPENSCCT_LAUNCHER_SMOKE_OUTPUT to a folder to keep a picture of each.
/// </summary>
internal static class WindowSmoke
{
    public static int Run(Func<AppBuilder, AppBuilder> configure)
    {
        string root = Path.Combine(Path.GetTempPath(), "openscct-launcher-ui-" + Guid.NewGuid().ToString("N"));
        int result = 1;
        using var server = new FixtureServer();
        using var http = new HttpClient(server);
        LauncherModel? model = null;
        try
        {
            configure(AppBuilder.Configure(() => new LauncherApp(() =>
            {
                var platform = new AvaloniaPlatform();
                model = new LauncherModel(new LauncherHost
                {
                    Layout = new LauncherLayout(root, LauncherPlatform.LinuxX64), Http = http, Version = "1.0.0",
                    GameUserData = Path.Combine(root, "user"), ThirdPartyNotices = ThirdPartyNotices.Text, FindSteam = () => null,
                }, platform);
                var window = new LauncherWindow(model, platform);
                window.Opened += async (_, _) =>
                {
                    result = await WalkAsync(window, model);
                    (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
                };
                return window;
            })).UsePlatformDetect()).StartWithClassicDesktopLifetime([]);
            return result;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Launcher window smoke failed: " + ex);
            return 1;
        }
        finally
        {
            model?.Dispose();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static async Task<int> WalkAsync(LauncherWindow window, LauncherModel model)
    {
        try
        {
            for (int wait = 0; model.State.Blades[0].Detail != "Version 1.0.0"; wait++)
            {
                if (wait == 100) throw new InvalidOperationException("The release list did not reach the window.");
                await Task.Delay(100);
            }

            foreach (double width in new[] { 1180d, 720d })
            {
                window.Width = width;
                foreach (LauncherPage page in Enum.GetValues<LauncherPage>())
                {
                    model.ShowPage(page);
                    await Task.Delay(400);
                    string name = $"{page}-{width}".ToLowerInvariant();
                    int controls = window.GetVisualDescendants().OfType<Control>().Count(c => c.IsEffectivelyVisible && c.Focusable && c.Bounds is { Width: > 0, Height: > 0 });
                    if (controls < 5) throw new InvalidOperationException($"The page {name} shows only {controls} controls.");
                    Check(window, name);
                }
            }

            model.Open(new LauncherRequest(LauncherRequestKind.Map, "SmokeExtra"));
            await Task.Delay(400);
            if (model.State is not { Page: LauncherPage.Maps, Maps.Highlight: "SmokeExtra" }) throw new InvalidOperationException("A map link did not open the Maps page.");
            Check(window, "map-link");
            if (ThirdPartyNotices.Text().Length < 100_000) throw new InvalidOperationException("The third-party notices are not complete.");
            Console.WriteLine("Launcher window smoke passed: four pages in two widths, a map link and the notices.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Launcher window smoke failed: " + ex);
            return 1;
        }
    }

    /// <summary>An empty window is a picture of a few hundred bytes.</summary>
    private static void Check(Window window, string name)
    {
        using var image = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
        image.Render(window);
        using var file = new MemoryStream();
        image.Save(file, PngBitmapEncoderOptions.Default);
        if (file.Length < 20_000) throw new InvalidOperationException($"The page {name} was drawn empty.");
        if (Environment.GetEnvironmentVariable("OPENSCCT_LAUNCHER_SMOKE_OUTPUT") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), file.ToArray());
    }
}
