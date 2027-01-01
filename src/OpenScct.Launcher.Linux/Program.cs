using System;
using Avalonia;
using OpenScct.Launcher.UI;

namespace OpenScct.Launcher.Linux;

/// <summary>The launcher on Linux. The window and the logic are shared with Windows.</summary>
internal sealed class Program : LauncherStarter
{
    [STAThread]
    private static int Main(string[] args)
    {
        var program = new Program();
        switch (args)
        {
            case ["--version"]:
                Console.WriteLine(program.Version);
                return 0;
            case ["--smoke"]:
                return LauncherSmoke.Run();
            case ["--smoke-ui"]:
                return WindowSmoke.Run(Options);
        }

        if (!OperatingSystem.IsLinux())
        {
            Console.Error.WriteLine("This launcher is for Linux. Use OpenSCCT.Launcher.exe on Windows.");
            return 2;
        }

        return program.Run(args);
    }

    protected override LauncherPlatform Target => LauncherPlatform.LinuxX64;

    protected override void Tell(string message) => Console.Error.WriteLine(message);

    protected override string? CrashHint => "The launcher needs an X11 desktop or XWayland, with fontconfig, libX11, libICE and libSM.";

    protected override AppBuilder Configure(AppBuilder app) => Options(app);

    /// <summary>Glx first. Virtual machines and old drivers draw in software.</summary>
    private static AppBuilder Options(AppBuilder app) => app.With(new X11PlatformOptions { RenderingMode = [X11RenderingMode.Glx, X11RenderingMode.Software] });
}
