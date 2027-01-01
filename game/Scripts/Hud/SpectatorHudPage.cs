using System;
using System.Globalization;
using Godot;
using OpenScctGame.Hud.Magma;
using OpenScctGame.Options;

namespace OpenScctGame.Hud;

/// <summary>P_SpectatorMode, the page of a dead player or spectator (spec/hud/spectator-page.md).</summary>
public sealed class SpectatorHudPage : HudPage
{
    public const string PageName = "P_SpectatorMode";

    private bool _watchingShown;
    private bool _switchShown;
    private string _lives = "";
    private string _watched = "";

    public SpectatorHudPage(HudAssets assets, HudOptions? options = null)
        : base(assets, PageName, options)
    {
        if (Panel is { } panel)
        {
            // The texts that start hidden. The console's button art never shows.
            foreach (string w in new[] { "textNoRespawnLeft", "textRespawnInTime", "textRespawnTime", "textWatching", "Element11",
                         "Element10", "Element", "bouton01", "bouton02", "textSpyLivesSD", "textMercLivesSD" })
            {
                panel.Widget(w).Hidden = true;
            }
        }
    }

    /// <summary>
    /// Key tokens in the page's texts and their commands: \ACTION2 hides the HUD (GadTorcheSwitch), \PRIMARYFIRE
    /// switches the player (Fire).
    /// </summary>
    [OpenScct.Provenance.Provenance(OpenScct.Provenance.ProvenanceKind.Estimated, "Magma.int [A_Spectator] tokens; the token-to-command table is inferred from the spectating rules (spec/game/spectating.md rules 6, 10, 13)")]
    public static readonly (string Token, string Command, string StockKey)[] KeyTokens =
    [
        (@"\ACTION2", "GadTorcheSwitch", "E"),
        (@"\PRIMARYFIRE", "Fire", "LeftMouse"),
    ];

    public static string ReplaceKeys(string text, Func<string, string?>? keyName)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach ((string token, string command, string stock) in KeyTokens)
        {
            if (text.Contains(token, StringComparison.Ordinal))
            {
                string? key = keyName?.Invoke(command);
                if (key is null && command == Controls.SpectatorHudKey.Command) key = keyName?.Invoke(Controls.SpectatorHudKey.Partner);
                text = text.Replace(token, key ?? stock, StringComparison.Ordinal);
            }
        }

        return text;
    }

    /// <summary>Always the spy's colours. The page has its own look.</summary>
    public override HudSide Side => HudSide.Spy;

    public MagmaNode? Panel => Area("Spectator");

    protected override void Drive(HudSnapshot s, float dt)
    {
        HudSpectator v = s.Spectator;
        MagmaNode? panel = Panel;
        if (panel is null)
        {
            return;
        }

        SetShown(panel, v.Active && !v.GameEnded, restart: false);
        HideAll("GameInvite");
        DrivePlayers(s);
        if (!v.Active || v.GameEnded)
        {
            return;
        }

        panel.Widget("bouton01").Hidden = true;
        panel.Widget("bouton02").Hidden = true;
        foreach (string w in new[] { "textHide", "Element11" })
        {
            int i = panel.Area.WidgetIndex(w);
            if (i >= 0)
            {
                SetText(panel, w, ReplaceKeys(panel.Area.Widgets[i].Text, Options.InputName));
            }
        }

        SetText(panel, "textNbObjectives", v.Objectives);
        SetText(panel, "textNbRemainingTime", v.RemainingTime);

        // A text keeps its last value when there is no new one (a visitor without a target).
        if (v.Lives.Length > 0)
        {
            _lives = v.Lives;
        }

        if (v.Watched.Length > 0 || (!v.Visitor && !v.ShowWatching))
        {
            _watched = v.Watched;
        }

        SetText(panel, "textNbDeaths", _lives);
        SetText(panel, "textPlayerWatched", _watched);
        panel.Widget("textTeamLives").Hidden = !v.ShowTeamLives;
        panel.Widget("textNbTeamLives").Hidden = !v.ShowTeamLives;
        if (v.ShowTeamLives)
        {
            SetText(panel, "textNbTeamLives", v.TeamLives);
        }

        // Once shown, these two stay.
        _watchingShown |= v.ShowWatching;
        _switchShown |= v.ShowSwitchPlayer;
        panel.Widget("textWatching").Hidden = !_watchingShown;
        panel.Widget("Element11").Hidden = !_switchShown;

        SetText(panel, "textTip", v.Tip);
        bool respawn = v.RespawnIn > 0;
        panel.Widget("textRespawnInTime").Hidden = !respawn;
        panel.Widget("textRespawnTime").Hidden = !respawn;
        SetText(panel, "textRespawnTime", respawn ? v.RespawnIn.ToString(CultureInfo.InvariantCulture) : "");
        panel.Widget("textNoRespawnLeft").Hidden = !v.NoRespawn;
    }

    /// <summary>Forgets the last values, for a new spectator.</summary>
    public void Reset()
    {
        _watchingShown = _switchShown = false;
        _lives = _watched = "";
    }
}
