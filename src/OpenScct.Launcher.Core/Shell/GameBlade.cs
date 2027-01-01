using System;
using System.Collections.Generic;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.Update;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Shell;

/// <summary>What is known of the game.</summary>
/// <param name="Update">A newer version with a build for this system, or null.</param>
/// <param name="Newest">The version an install would bring, or null while it is not known.</param>
/// <param name="Nothing">Why there is nothing to install, or null.</param>
/// <param name="Size">What the update downloads, once it is known.</param>
/// <param name="Joining">A session from the website waits for the game.</param>
internal sealed record GameFacts(SemVersion? Installed, SemVersion? Pending, bool Damaged, GameFilesStatus Files, SemVersion? Update, SemVersion? Newest,
    string? Nothing, UpdateSize? Size, bool Joining, int? MapUpdates)
{
    /// <summary>Maps that are not here and run with the installed version.</summary>
    public int MapsToGet { get; init; }

    /// <summary>A newer version that came out without a build for this system.</summary>
    public SemVersion? WithoutBuild { get; init; }

    /// <summary>The published version to use, when the installed one is not published any more.</summary>
    public SemVersion? Instead { get; init; }
}

internal sealed record GameActions(Action Install, Action GetFiles, Action Play, Action PlayOld, Action Show, Action Check, Action Maps, Action News)
{
    public Action UseNewest { get; init; } = () => { };
}

internal static class GameBlade
{
    public static BladeState Create(GameFacts game, Situation now, GameActions act)
    {
        string? maps = (game.MapUpdates, game.MapsToGet) switch
        {
            (1, _) => "1 map update",
            (> 1, _) => game.MapUpdates + " map updates",
            (_, 1) => "1 map available",
            (_, > 1) => game.MapsToGet + " maps available",
            _ => null,
        };
        var blade = new BladeBuilder(LauncherProduct.Game, now,
        [
            new UiAction("Maps", act.Maps, maps, ActionIcon.Open),
            new UiAction("What’s new", act.News, (game.Update ?? game.Installed ?? game.Newest) is { } notes ? $"Version {notes}" : null, ActionIcon.Open),
        ]);
        bool supported = GodotSteamContent.SupportsClient(game.Installed), playable = game is { Installed: not null, Damaged: false } && supported && game.Files.Ready;
        UiAction? old = blade.Old(playable, game.Joining ? "Join without updating" : Wording.PlayOld, game.Installed, act.PlayOld);
        UiAction? join = game.Joining ? new UiAction("Join", act.PlayOld, "The session from the website", ActionIcon.Play) : null;

        string whileRunning = game.Pending is { } next ? $"Update {next} starts after you close it" : game.Update is not null ? "Updates wait until you close it" : $"Version {game.Installed}";
        if (blade.Common(whileRunning, act.Show, alsoRunning: [join], alsoFailed: [old]) is { } common) return common;

        string main = game.Joining ? "Join" : Wording.Play;
        // The game has closed. Play finishes the update first.
        if (game is { Pending: { } pending, Damaged: false, Files.Ready: true }) return blade.State("Ready to play", $"Version {pending}", main, act.Play, plays: true);
        if (game is { Damaged: true, Instead: { } whole })
            return blade.State("OpenSCCT needs repair", $"Version {game.Installed} is not published any more, so it cannot be repaired.", $"Use version {whole}", act.UseNewest, status: "Needs repair", severity: Severity.Warning);
        if (game.Damaged) return blade.State("OpenSCCT needs repair", "Program files are missing. Your settings and maps are kept.", Wording.Repair, act.Install, status: "Needs repair", severity: Severity.Warning);
        if (game.Installed is not { } installed)
        {
            string detail = game.Newest is { } newest ? $"Version {newest}" : now.Checking ? "Looking for the newest version" : now.CheckProblem ?? game.Nothing ?? string.Empty;
            return game.Nothing is not null && now.CheckProblem is null ? blade.State("OpenSCCT isn’t installed", game.Nothing, "Check again", act.Check, status: "Not installed")
                : blade.State("OpenSCCT isn’t installed", detail, Wording.Install, act.Install, status: "Not installed");
        }

        if (game.Update is { } update)
        {
            string detail = game.Size switch
            {
                { Kept: > 0 } size => $"{Wording.Of(size.Kept, size.Total)} is already here",
                { Total: > 0 } size => $"{Wording.Size(size.Total)} to download",
                _ => supported ? $"Version {installed} is installed" : $"Version {installed} is too old to play",
            };
            return blade.State($"Update {update} is ready", detail, Wording.Update, act.Install, status: "Update ready", first: [old]);
        }

        if (!supported) return blade.State("OpenSCCT has to be updated", blade.Version(installed), "Check again", act.Check, status: "Update needed", severity: Severity.Warning);
        if (!game.Files.Ready)
        {
            return game.Files.Unfinished is { } part
                ? blade.State("The game files are not complete", Left(part), Wording.Resume, act.GetFiles, status: "Not complete")
                : blade.State("The game files are missing", "Maps, characters and sounds", "Download", act.GetFiles, status: "Files missing");
        }

        if (game.Files.Update is { } files)
        {
            bool begun = game.Files.Unfinished is { Done: > 0 };
            return blade.State("New game files are ready", begun ? Left(game.Files.Unfinished!) : $"{Wording.Size(files.Bytes)} to download",
                begun ? Wording.Resume : Wording.Update, act.GetFiles, status: "Update ready", first: [old]);
        }

        if (game.Instead is { } published)
            return blade.State(game.Joining ? "Ready to join" : "Ready to play", $"Version {installed} is not published any more. It still plays.", main, act.Play, plays: true,
                first: [new UiAction($"Use version {published}", act.UseNewest, "The newest published version", Enabled: now.Busy is null)]);

        string version = blade.Version(installed) + (game.WithoutBuild is { } other ? $". Version {other} is not out for this system yet." : string.Empty);
        return blade.State(game.Joining ? "Ready to join" : "Ready to play", version, main, act.Play, plays: true);
    }

    private static string Left(UnfinishedGameFiles part) => part.BytesLeft is { } bytes ? $"{Wording.Size(bytes)} left to download" : $"{part.Done} of {part.Total} downloads are here";
}
