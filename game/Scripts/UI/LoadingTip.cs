using System;
using Godot;
using OpenScct.Game.SBase;
using OpenScctGame.Play.Session;

namespace OpenScctGame.UI;

/// <summary>
/// A tip on the loading pages (enh:ui.tips): one of the side's aTipStrings from Enhanced 4.0. The original shows tips
/// only on the death page. Key tokens become the player's keys.
/// </summary>
public static class LoadingTip
{
    /// <summary>A random tip of the side, or an empty string without the converted text.</summary>
    public static string Pick(bool merc)
    {
        STeamInfo team = merc ? new STeamDefenseur() : new STeamAttaquant();
        if (team.aTipStrings.Count == 0)
        {
            return string.Empty;
        }

        string tip = team.aTipStrings[Random.Shared.Next(team.aTipStrings.Count)];
        return OpenScctGame.Tutorials.TutorialText.WithKeys(tip, merc ? PlaySide.Merc : PlaySide.Spy);
    }
}
