using System;
using OpenScct.Core;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;

namespace OpenScctGame.UI;

/// <summary>
/// A map's two briefing pages for one side, filled from SMapSettings (<c>ui/mapinfo.json</c>) like GUI.Briefing and
/// GUI.BriefingDeux. Page 1: ExplicationModeSpy / Sentry, the objective name (TextSpy / TextSentry) and
/// ExpliMapInBriefSpy / Sentry. Page 2: ExpliModeInBriefSpy / Sentry and LegendMapInBrief ("|" splits lines).
/// </summary>
public sealed record BriefingPages(string Title, string Objective, string ObjectiveName, string MapBrief, string ModeBrief, string Legend)
{
    /// <summary>Page 1's title (GUI.Briefing Titre).</summary>
    public const string MainObjectiveTitle = "MISSION MAIN OBJECTIVE";

    public bool IsEmpty => Objective.Length == 0 && MapBrief.Length == 0 && ModeBrief.Length == 0 && Legend.Length == 0;

    /// <summary>The pages for a mode and side.</summary>
    [OpenScct.Provenance.PortOf("uc:GUI.Briefing:InitComponent", Spec = "spec/game/lobby-and-match-creation.md#briefing")]
    [OpenScct.Provenance.PortOf("uc:GUI.Briefing:RefreshText", Spec = "spec/game/lobby-and-match-creation.md#briefing")]
    [OpenScct.Provenance.PortOf("uc:GUI.BriefingDeux:InitComponent", Spec = "spec/game/lobby-and-match-creation.md#briefing")]
    public static BriefingPages For(USMapSettings? settings, EGameMode mode, bool spy)
    {
        if (settings is null)
        {
            return new BriefingPages(MainObjectiveTitle, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);
        }

        string objective = string.Empty;
        int rules = settings.SearchForGameMode(USMatchInfo.RulesModeFor(mode));
        if (rules >= 0 && rules < settings.ModesStrings.Count)
        {
            FGameModeInfoStrings w = settings.ModesStrings[rules];
            objective = spy ? w.ExplicationModeSpy : w.ExplicationModeSentry;
        }

        // BriefingDeux looks the mode itself up (not its rules mode), so Merc Deathmatch finds no entry there.
        string modeBrief = string.Empty;
        int own = settings.SearchForGameMode(mode);
        if (own >= 0 && own < settings.ModesStrings.Count)
        {
            FGameModeInfoStrings w = settings.ModesStrings[own];
            modeBrief = spy ? w.ExpliModeInBriefSpy : w.ExpliModeInBriefSentry;
        }

        string name = UcText.Get("GUI.GUIController", spy ? "TextSpy" : "TextSentry", (int)mode, string.Empty);
        return new BriefingPages(MainObjectiveTitle, Lines(objective), name, Lines(spy ? settings.ExpliMapInBriefSpy : settings.ExpliMapInBriefSentry),
            Lines(modeBrief), Lines(settings.LegendMapInBrief));
    }

    /// <summary>The original's multi-line labels break at "|".</summary>
    private static string Lines(string? text) => (text ?? string.Empty).Replace("|", "\n", StringComparison.Ordinal).Trim();
}
