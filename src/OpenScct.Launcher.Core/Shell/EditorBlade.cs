using System;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Shell;

/// <param name="Missing">The installed Editor lacks the game, its files or a new enough version.</param>
/// <param name="Interrupted">An update of its own stopped halfway and has to be finished first.</param>
/// <inheritdoc cref="GameFacts"/>
internal sealed record EditorFacts(SemVersion? Installed, bool Damaged, bool Interrupted, bool Missing, SemVersion? Update, SemVersion? Newest, string? Nothing);

internal sealed record EditorActions(Action Install, Action Finish, Action Open, Action OpenOld, Action Show, Action Check, Action News);

internal static class EditorBlade
{
    public static BladeState Create(EditorFacts editor, Situation now, EditorActions act)
    {
        var blade = new BladeBuilder(LauncherProduct.Editor, now,
            [new UiAction("What’s new", act.News, (editor.Update ?? editor.Installed ?? editor.Newest) is { } notes ? $"Version {notes}" : null, ActionIcon.Open)]);
        bool opens = editor is { Installed: not null, Missing: false, Interrupted: false };
        UiAction? old = blade.Old(opens, Wording.OpenOld, editor.Installed, act.OpenOld);
        if (blade.Common(editor.Update is null ? $"Version {editor.Installed}" : "Updates wait until you close it", act.Show, alsoFailed: [old]) is { } common) return common;

        if (editor.Interrupted) return blade.State("An update was interrupted", "Finish it to open the Editor", "Finish update", act.Finish, status: "Needs repair", severity: Severity.Warning);
        if (editor.Damaged) return blade.State("The Editor needs repair", "Program files are missing. Your projects are kept.", Wording.Repair, act.Install, status: "Needs repair", severity: Severity.Warning);
        if (editor.Installed is not { } installed)
        {
            if (editor.Nothing is not null && now.CheckProblem is null) return blade.State("Not installed", editor.Nothing, "Check again", act.Check);
            return blade.State("Not installed", editor.Newest is { } version ? $"Version {version}" : now.Checking ? "Looking for the newest version" : now.CheckProblem ?? string.Empty, Wording.Install, act.Install);
        }

        if (editor.Update is { } update) return blade.State($"Update {update} is ready", $"Version {installed} is installed", Wording.Update, act.Install, status: "Update ready", first: [old]);
        if (editor.Missing) return blade.State("The Editor needs the game", "OpenSCCT and its game files are installed for it", Wording.Install, act.Install, status: "Not complete");
        return blade.State("Ready to open", blade.Version(installed), Wording.Open, act.Open, plays: true);
    }
}
