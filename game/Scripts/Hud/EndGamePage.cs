using System;
using Godot;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;
using OpenScctGame.Hud.Magma;

namespace OpenScctGame.Hud;

/// <summary>
/// P_EndGame, the end-of-match banner (docs/HUD.md "End banner"). <c>GameEnded.BeginState</c> opens it when the round
/// ends (spec/game/end-of-round.md rules 17 and 18). Shows You Win or You Lose once the winner has replicated, or
/// Chapter Completed in a tutorial. The end menu opens over it.
/// </summary>
public sealed class EndGamePage
{
    public const string PageName = "P_EndGame";

    public const string YouWin = "YouWin";

    public const string YouLose = "YouLose";

    /// <summary>The tutorial's area. The package spells it this way.</summary>
    public const string Finish = "YouFinsih";

    public const string FinishSpect = "YouFinishSpect";

    /// <summary>Hides every area, like the page's init (0x10b26f40).</summary>
    public EndGamePage(HudAssets assets)
    {
        ArgumentNullException.ThrowIfNull(assets);
        MagmaPackage package = assets.Hud;
        if (!package.Pages.TryGetValue(PageName, out int area))
        {
            throw new InvalidOperationException($"page {PageName} is not in the Hud package");
        }

        Root = new MagmaNode(package, area);
        // A full-screen page, stretched like the game's others. Otherwise a wide screen shows a strip beside it.
        Renderer = new MagmaRenderer { TextureSize = assets.TextureSize, StretchAll = true };
        foreach (MagmaNode child in Root.Children)
        {
            child.SetVisible(false);
        }
    }

    /// <summary>You Win or You Lose from its first frame, for the results screen.</summary>
    public EndGamePage(HudAssets assets, bool won)
        : this(assets)
    {
        Show(won ? YouWin : YouLose);
    }

    public MagmaNode Root { get; }

    public MagmaRenderer Renderer { get; }

    public MagmaDrawList DrawList { get; } = new();

    /// <summary>The shown area, or null.</summary>
    public string? Shown { get; private set; }

    /// <summary>
    /// The area for the local controller (update 0x10b26ce0): Chapter Completed in a tutorial, nothing until
    /// <c>GRI.WinningTeam</c> replicates or without a team, else You Win or You Lose.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "P_EndGame update 0x10b26ce0: tutorial -> A_Finish; WinningTeam 255 or PRI.Team None -> nothing; PRI.Team.TeamIndex == WinningTeam -> A_YouWin, else A_YouLose")]
    public static string? AreaFor(PlayerController? pc, bool tutorial)
    {
        if (pc is null)
        {
            return FinishSpect;
        }

        if (tutorial)
        {
            return Finish;
        }

        if (pc.GameReplicationInfo is not { WinningTeam: not 255 } gri || pc.PlayerReplicationInfo?.Team is not { } team)
        {
            return null;
        }

        // OpenSCCT: a death that decided the round plays first (end-of-round.md rule 24).
        if (pc is OpenScct.Game.SBase.SPlayerController { RoundResultShown: false, bGameEnded: true })
        {
            return null;
        }

        return team.TeamIndex == gri.WinningTeam ? YouWin : YouLose;
    }

    /// <summary>Shows <paramref name="areaName"/> and hides the others. Restarts it only if it was hidden.</summary>
    public void Show(string? areaName)
    {
        if (areaName is null)
        {
            return;
        }

        foreach (MagmaNode child in Root.Children)
        {
            bool show = string.Equals(child.Name, areaName, StringComparison.OrdinalIgnoreCase);
            if (show && !child.Visible)
            {
                child.SetVisible(true);
                child.Restart();
            }
            else if (!show && child.Visible)
            {
                child.SetVisible(false);
            }
        }

        Shown = areaName;
    }

    public void Update(float dt, Vector2 screen)
    {
        Root.Tick(dt);
        DrawList.Clear();
        Renderer.DrawPage(Root, screen, DrawList);
    }
}
