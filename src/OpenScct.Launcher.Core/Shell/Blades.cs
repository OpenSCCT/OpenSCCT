using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenScct.Launcher.Shell;

/// <summary>Work that ended early, on the blade of the product it was for.</summary>
/// <param name="Short">The line on the closed blade.</param>
/// <param name="Retry">Does exactly what failed once more.</param>
/// <param name="Extra">A second way out, such as closing the program that is in the way.</param>
internal sealed record Failure(string Heading, string Detail, string Short, UiAction Retry, UiAction? Extra = null)
{
    /// <param name="what">What stopped, when it was no download: "The update".</param>
    public static Failure From(WorkResult result, string what, Action retry, UiAction? extra = null)
    {
        Exception problem = result.Problem!;
        string text = Problems.Text(problem);
        if (!Problems.IsConnection(problem)) return new($"{what} stopped", text, $"{Word(what)} stopped", new UiAction(Wording.TryAgain, retry, Style: ActionStyle.Primary), extra);
        bool kept = result.Last is { Total: > 0, Received: > 0 };
        string rest = kept ? $" {Wording.Of(result.Last.Received, result.Last.Total)} is kept." : string.Empty;
        return new("The download stopped", text + rest, "Download stopped", new UiAction(kept ? Wording.Resume : Wording.TryAgain, retry, Style: ActionStyle.Primary), extra);
    }

    private static string Word(string what) => what.StartsWith("The ", StringComparison.Ordinal) ? char.ToUpperInvariant(what[4]) + what[5..] : what;
}

/// <summary>What is going on around a product, whatever the product is.</summary>
/// <param name="Work">Work that this blade shows.</param>
/// <param name="Busy">Why nothing can be installed now, or null.</param>
/// <param name="BusyPlay">Why it cannot be started now, or null.</param>
internal sealed record Situation(Work? Work = null, string? Busy = null, string? BusyPlay = null, bool Running = false,
    bool Starting = false, bool Checking = false, string? CheckProblem = null, Failure? Failure = null);

/// <summary>Builds a blade. Every state goes through here, so a button that has to wait always says why.</summary>
internal sealed class BladeBuilder(LauncherProduct product, Situation now, IReadOnlyList<UiAction> links)
{
    private static readonly UiAction None = new(string.Empty, () => { }, Style: ActionStyle.Primary, Enabled: false);

    /// <param name="main">What the yellow button says and does.</param>
    /// <param name="plays">The button starts the product instead of changing files.</param>
    /// <param name="first">The buttons before the links that are always there.</param>
    public BladeState State(string heading, string detail, string main, Action run, bool plays = false, string? status = null, Severity severity = Severity.Info,
        IReadOnlyList<UiAction?>? first = null)
    {
        string? wait = plays ? now.BusyPlay : now.Busy;
        var action = new UiAction(main, run, Icon: plays ? ActionIcon.Play : ActionIcon.None, Style: ActionStyle.Primary, Enabled: wait is null);
        return new BladeState(product, Wording.Name(product), status ?? heading, heading, wait ?? detail, severity, action, [.. first?.OfType<UiAction>() ?? [], .. links]);
    }

    /// <summary>The states every product has alike: work, a running program, one that starts, and a failure.</summary>
    public BladeState? Common(string runningDetail, Action show, string? running = null, IReadOnlyList<UiAction?>? alsoRunning = null, IReadOnlyList<UiAction?>? alsoFailed = null)
    {
        string name = Wording.Name(product);
        if (now.Work is { } work)
        {
            WorkStatus s = work.Status;
            string verb = s.Title.Split(' ')[0];
            string status = work.Stopping ? "Stopping" : s.Fraction is { } f ? $"{verb} {(int)(Math.Clamp(f, 0, 1) * 100)}%" : verb;
            var cancel = s.CanCancel && !work.Stopping ? new UiAction(Wording.Cancel, work.Cancel, Icon: ActionIcon.Cancel) : null;
            string detail = work.Stopping ? s.WhileStopping ?? "Stopping" : s.Detail;
            return new BladeState(product, name, status, s.Title, detail, Severity.Info, None, links, new WorkState(s.Title, detail, s.Fraction, cancel, work.Stopping), now.Running);
        }

        if (now.Running)
            return new BladeState(product, name, "Running", running ?? name + " is running", runningDetail, Severity.Info,
                new UiAction(product == LauncherProduct.Editor ? "Show Editor" : "Show game", show, Icon: ActionIcon.Open, Style: ActionStyle.Primary),
                [.. alsoRunning?.OfType<UiAction>() ?? [], .. links], Running: true);
        if (now.Starting)
            return new BladeState(product, name, "Starting", "Starting " + name, string.Empty, Severity.Info, None with { Text = "Starting" }, links);
        if (now.Failure is { } failure)
            return new BladeState(product, name, failure.Short, failure.Heading, now.Busy ?? failure.Detail, Severity.Error, failure.Retry with { Enabled = now.Busy is null },
                [.. new[] { failure.Extra }.Concat(alsoFailed ?? []).OfType<UiAction>(), .. links]);
        return null;
    }

    /// <summary>"Version 1.2.3", with the reason when a newer one could not be looked for.</summary>
    public string Version(object version) => $"Version {version}" + (now.CheckProblem is { } problem ? ". " + problem : string.Empty);

    /// <summary>A large button that starts what is installed, beside an update.</summary>
    public UiAction? Old(bool can, string text, object? version, Action run) => can
        ? new UiAction(text, run, $"Version {version}", ActionIcon.Play, Enabled: now.BusyPlay is null) : null;
}
