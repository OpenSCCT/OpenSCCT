using System;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Shell;

/// <param name="FilesReady">Its maps and assets are built for the installed version.</param>
/// <param name="HasSource">The Steam copy they are built from was found.</param>
/// <inheritdoc cref="GameFacts"/>
internal sealed record UnrealFacts(SemVersion? Installed, SemVersion? Pending, bool Damaged, bool FilesReady, bool HasSource, SemVersion? Update, SemVersion? Newest, string? Nothing);

internal sealed record UnrealActions(Action Install, Action Build, Action Play, Action PlayOld, Action Show, Action Check, Action News);

internal static class UnrealBlade
{
    public static BladeState Create(UnrealFacts unreal, Situation now, UnrealActions act)
    {
        var blade = new BladeBuilder(LauncherProduct.Unreal, now,
            [new UiAction("What’s new", act.News, (unreal.Update ?? unreal.Installed ?? unreal.Newest) is { } notes ? $"Version {notes}" : null, ActionIcon.Open)]);
        bool playable = unreal is { Installed: not null, Damaged: false, FilesReady: true };
        UiAction? old = blade.Old(playable, Wording.PlayOld, unreal.Installed, act.PlayOld);
        string whileRunning = unreal.Pending is { } next ? $"Update {next} starts after you close it" : unreal.Update is not null ? "Updates wait until you close it" : $"Version {unreal.Installed}";
        if (blade.Common(whileRunning, act.Show, alsoFailed: [old]) is { } common) return common;

        string source = unreal.HasSource ? "They are built from your Steam copy" : "Choose the folder of your Steam copy first";
        if (unreal.Pending is { } pending && playable) return blade.State("Ready to play", $"Version {pending}", Wording.Play, act.Play, plays: true);
        if (unreal.Damaged) return blade.State("OpenSCCT Unreal needs repair", "Program files are missing. Your maps are kept.", Wording.Repair, act.Install, status: "Needs repair", severity: Severity.Warning);
        if (unreal.Installed is not { } installed)
        {
            if (unreal.Nothing is not null && now.CheckProblem is null) return blade.State("Not installed", unreal.Nothing, "Check again", act.Check);
            return blade.State("Not installed", unreal.Newest is { } version ? $"Version {version}" : now.Checking ? "Looking for the newest version" : now.CheckProblem ?? string.Empty, Wording.Install, act.Install);
        }

        if (unreal.Update is { } update) return blade.State($"Update {update} is ready", $"Version {installed} is installed", Wording.Update, act.Install, status: "Update ready", first: [old]);
        if (!unreal.FilesReady) return blade.State("The game files are missing", source, unreal.HasSource ? "Build" : "Choose folder", act.Build, status: "Files missing");
        return blade.State("Ready to play", blade.Version(installed), Wording.Play, act.Play, plays: true);
    }
}
