using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpenScct.Launcher.UI.Film;

namespace OpenScct.LauncherFilm;

/// <summary>
/// Plays the launcher's background film and says what it costs.
/// <code>
/// check              plays, pauses, detaches and breaks the film without a screen; exits with 1 when something is wrong
/// play [s] [WxH]     plays it in a real window for some seconds (20) and prints frames, processor time and memory
/// cost [FILE.ivf]    decodes a whole film as fast as it goes, without a window, and prints the time a frame takes
/// still FILE.png     saves the first frame, as the control draws it
/// </code>
/// </summary>
internal static class Program
{
    private static string[] _args = [];
    private static int _failed;

    [STAThread]
    public static int Main(string[] args)
    {
        _args = args is [] ? ["check"] : args;
        if (_args[0] == "cost")
        {
            Cost();
            return 0;
        }

        AppBuilder app = AppBuilder.Configure<Application>();
        app = _args[0] == "play" ? app.UsePlatformDetect() : app.UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
        app.Start(Run, _args);
        return _failed;
    }

    private static void Run(Application app, string[] args)
    {
        Task work = _args[0] switch { "play" => Play(), "still" => Still(_args[1]), _ => Check() };
        work.ContinueWith(_ => Dispatcher.UIThread.BeginInvokeShutdown(DispatcherPriority.Normal), TaskScheduler.Default);
        Dispatcher.UIThread.MainLoop(default);
        work.GetAwaiter().GetResult();
    }

    private static async Task Play()
    {
        double seconds = _args.Length > 1 ? double.Parse(_args[1], CultureInfo.InvariantCulture) : 20;
        int[] size = _args.Length > 2 ? [.. _args[2].Split('x').Select(int.Parse)] : [980, 640];
        var film = new FilmView();
        var window = new Window { Width = size[0], Height = size[1], ShowActivated = false, ShowInTaskbar = false, Title = "Launcher film", Content = film };
        window.Show();
        await Task.Delay(3000);
        await Measure("still", film, seconds / 2);
        film.Playing = true;
        await Task.Delay(3000);
        await Measure("playing", film, seconds);
        film.Playing = false;
        await Task.Delay(1000);
        await Measure("paused", film, seconds / 2);
        window.Close();
    }

    private static async Task Measure(string name, FilmView film, double seconds)
    {
        using var process = Process.GetCurrentProcess();
        FilmCounts before = film.Counts;
        TimeSpan used = process.TotalProcessorTime;
        long started = Stopwatch.GetTimestamp(), allocated = GC.GetTotalAllocatedBytes();
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        double took = Stopwatch.GetElapsedTime(started).TotalSeconds;
        process.Refresh();
        double core = (process.TotalProcessorTime - used).TotalSeconds / took * 100;
        FilmCounts after = film.Counts;
        Console.WriteLine(FormattableString.Invariant(
            $"{name,-8} {(after.Shown - before.Shown) / took,5:F1} fps  left out {after.Dropped - before.Dropped,3}  step {after.Step}  one core {core,5:F1} %  computer {core / Environment.ProcessorCount,5:F2} %  private {process.PrivateMemorySize64 / 1e6,5:F0} MB  working set {process.WorkingSet64 / 1e6,5:F0} MB  managed {(GC.GetTotalAllocatedBytes() - allocated) / 1024.0 / took,5:F0} KB/s"));
    }

    private static unsafe void Cost()
    {
        using var stream = new MemoryStream(_args.Length > 1 ? File.ReadAllBytes(_args[1]) : Film());
        int count = BitConverter.ToInt32(stream.ToArray(), 24);
        using var process = Process.GetCurrentProcess();
        using var film = new FilmDecoder(stream);
        void* picture = System.Runtime.InteropServices.NativeMemory.Alloc((nuint)(film.Width * film.Height * 4));
        var decode = new double[count];
        var draw = new double[count];
        // The first pass warms everything up.
        TimeSpan used = default;
        for (int i = -count; i < count; i++)
        {
            if (i == 0) used = process.TotalProcessorTime;
            long started = Stopwatch.GetTimestamp();
            film.Next();
            long decoded = Stopwatch.GetTimestamp();
            film.Draw((nint)picture, film.Width * 4);
            if (i < 0) continue;
            decode[i] = Stopwatch.GetElapsedTime(started, decoded).TotalMilliseconds;
            draw[i] = Stopwatch.GetElapsedTime(decoded).TotalMilliseconds;
        }

        process.Refresh();
        double busy = (process.TotalProcessorTime - used).TotalMilliseconds / count;
        Array.Sort(decode);
        Console.WriteLine(FormattableString.Invariant(
            $"{film.Width}x{film.Height} {count} frames at {film.FramesPerSecond:F0} fps: decode {decode.Average():F2} ms (99% {decode[count * 99 / 100]:F2}, longest {decode[^1]:F2}), to BGRA {draw.Average():F2} ms, processor {busy:F2} ms a frame = {busy * film.FramesPerSecond / 10:F1} % of a core; private {process.PrivateMemorySize64 / 1e6:F0} MB"));
        System.Runtime.InteropServices.NativeMemory.Free(picture);
    }

    private static async Task Still(string path)
    {
        var film = new FilmView { Playing = true };
        var window = new Window { Width = 1600, Height = 900, Content = film };
        window.Show();
        await Until(() => film.Shown >= 0);
        film.Playing = false;
        await Task.Delay(200);
        window.CaptureRenderedFrame()!.Save(path, new PngBitmapEncoderOptions());
        Console.WriteLine($"frame {film.Shown}");
        window.Close();
    }

    private static async Task Check()
    {
        // The film as it ships.
        var film = new FilmView();
        var window = new Window { Width = 980, Height = 640, Content = film };
        window.Show();
        await Task.Delay(300);
        Expect("rests until it is asked to play", film.Shown == -1 && film.Counts.Decoded == 0);
        Expect("shows the still at once", Lit(window));
        film.Playing = true;
        await Until(() => film.Shown > 20);
        Expect("plays", film.Shown > 20 && !film.Broken);
        Expect("draws the film", Lit(window));
        film.Playing = false;
        await Task.Delay(150);
        (int shown, int decoded) = (film.Shown, film.Counts.Decoded);
        await Task.Delay(500);
        Expect("stands still when paused", film.Shown == shown && film.Counts.Decoded == decoded);
        film.Playing = true;
        await Until(() => film.Shown > shown);
        Expect("goes on from the same place", film.Shown > shown && film.Shown < shown + 20);
        window.Content = null;
        int left = film.Shown;
        await Task.Delay(400);
        Expect("ends its thread outside the window", film.Counts == default && film.Shown == left);
        window.Content = film;
        await Until(() => film.Counts.Shown > 2);
        Expect("goes on from there when it returns", film.Shown >= left && film.Shown < left + 30);
        window.Content = null;

        // The end of the film: the last second and the first follow each other without a gap.
        byte[] bytes = Film();
        using (var stream = new MemoryStream(bytes))
        using (var decoder = new FilmDecoder(stream))
        {
            int count = BitConverter.ToInt32(bytes, 24);
            decoder.Seek(count - 2);
            int[] order = new int[4];
            double longest = 0;
            for (int i = 0; i < order.Length; i++)
            {
                long started = Stopwatch.GetTimestamp();
                decoder.Next();
                longest = Math.Max(longest, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                order[i] = decoder.Index;
            }

            Expect("starts again after its last frame", order.SequenceEqual([count - 2, count - 1, 0, 1]));
            // Only told: on a busy computer any frame can be held up.
            Console.WriteLine(FormattableString.Invariant($"        the slowest of these four frames took {longest:F1} ms of {1000 / decoder.FramesPerSecond:F0}"));
        }

        Pace();

        // Films that cannot be played.
        await Fallback(window, "a missing film", () => null);
        await Fallback(window, "an empty film", () => new MemoryStream());
        await Fallback(window, "a file that is no film", () => new MemoryStream(new byte[5000]));
        await Fallback(window, "a film without frames", () => new MemoryStream(bytes[..32]));
        await Fallback(window, "a film that was cut off", () => new MemoryStream(bytes[..(bytes.Length / 400)]));
        byte[] damaged = [.. bytes];
        new Random(1).NextBytes(damaged.AsSpan(20_000, 500_000));
        await Fallback(window, "a damaged film", () => new MemoryStream(damaged));
        window.Close();
        Console.WriteLine(_failed == 0 ? "All checks passed." : "Some checks failed.");
    }

    /// <summary>A computer that is too slow is asked for less, and for more again once it keeps up.</summary>
    private static void Pace()
    {
        var pace = new FilmPace();
        long now = 1;
        void Run(double seconds, int lateOfTen)
        {
            for (int i = 0; i < seconds * 30 && pace.Step != 0; i += pace.Step) pace.Add(i % 10 < lateOfTen, now += Stopwatch.Frequency / 30 * pace.Step);
        }

        Run(60, 2);
        Expect("a few late frames change nothing", pace.Step == 1);
        Run(3, 10);
        Run(5, 0);
        Expect("neither does a hitch of a few seconds", pace.Step == 1);
        for (int i = 0; i < 40; i++) pace.Add(false, now += Stopwatch.Frequency / 5, 5);
        Expect("late for longer shows every second frame", pace.Step == 2);
        Run(50, 0);
        Expect("and stays there for a while", pace.Step == 2);
        Run(20, 0);
        Expect("then tries every frame again", pace.Step == 1);
        Run(8, 5);
        Run(100, 0);
        Expect("and waits longer after it failed again", pace.Step == 2);
        for (int i = 0; pace.Step != 0 && i < 100; i++) pace.Add(true, now += Stopwatch.Frequency / 15);
        Expect("still late stands still", pace.Step == 0);
        pace.Resume();
        Expect("and tries again with every second frame", pace.Step == 2);
    }

    private static async Task Fallback(Window window, string what, Func<Stream?> open)
    {
        var film = new FilmView(open, () => typeof(FilmView).Assembly.GetManifestResourceStream("OpenScct.Launcher.UI.art.flight.jpg")) { Playing = true };
        window.Content = film;
        await Until(() => film.Broken);
        Expect(what + " leaves the still", film.Broken && film.Shown == -1 && Lit(window));
        window.Content = null;
    }

    private static byte[] Film()
    {
        using Stream stream = typeof(FilmView).Assembly.GetManifestResourceStream("OpenScct.Launcher.UI.film.ivf")!;
        var all = new MemoryStream();
        stream.CopyTo(all);
        return all.ToArray();
    }

    /// <summary>The window shows a picture and not only its background.</summary>
    private static unsafe bool Lit(Window window)
    {
        using WriteableBitmap? picture = window.CaptureRenderedFrame();
        if (picture is null) return false;
        using var pixels = picture.Lock();
        uint first = *(uint*)pixels.Address;
        int other = 0;
        for (int y = 0; y < pixels.Size.Height; y += 8)
        {
            for (int x = 0; x < pixels.Size.Width; x += 8)
            {
                if (((uint*)(pixels.Address + (y * pixels.RowBytes)))[x] != first) other++;
            }
        }

        return other > 1000;
    }

    private static async Task Until(Func<bool> done)
    {
        long started = Stopwatch.GetTimestamp();
        while (!done() && Stopwatch.GetElapsedTime(started).TotalSeconds < 10) await Task.Delay(10);
    }

    private static void Expect(string what, bool holds)
    {
        Console.WriteLine((holds ? "ok      " : "FAILED  ") + what);
        if (!holds) _failed = 1;
    }
}
