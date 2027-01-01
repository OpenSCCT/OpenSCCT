using System;
using System.Collections.Generic;
using Godot;
using OpenScctGame.Hud;

namespace OpenScctGame.Options;

public partial class OptionsMenu
{
    private readonly List<Action> _hudAreaRows = new();

    /// <summary>One switch per part of the HUD, first on the HUD page.</summary>
    private void HudAreaControls(GridContainer grid)
    {
        _hudAreaRows.Clear();
        Section(grid, "HUD areas", "Choose which parts of the HUD you see. Move, resize and fade them in the HUD editor.");
        Choice(grid, "HUD colour", "hud_colour", HudPalette.All, _edit.HudColour, v => _edit.HudColour = v, HudPalette.Label);
        _controls["hud_colour"].TooltipText = "The colour of the HUD's lines and text for both teams. The normal look is green for spies and orange for " +
            "mercenaries. Team colours, alarms, warnings and your own crosshair keep their colours. The HUD editor shows it.";
        Area(grid, "Event log", "event_log", HudAreas.EventLogs, () => HudAreas.EventLog(_edit), v => HudAreas.SetEventLog(_edit, v),
            "Kills, knockouts, joins and other match events. Modern is the feed in the corner. Classic writes them as the original game's message lines.");
        Area(grid, "Location name", "show_location", HudAreas.Roles, () => HudAreas.LocationShown(_edit), v => HudAreas.ShowLocation(_edit, v),
            "The name of the place you are in, near the radar.");
        Area(grid, "Teammate names through walls", "teammate_names", HudAreas.Roles,
            () => HudAreas.Role(_edit.TeammateNamesSpy, _edit.TeammateNamesMerc),
            v => (_edit.TeammateNamesSpy, _edit.TeammateNamesMerc) = HudAreas.Roled(v),
            "The names of living teammates over their heads.");
        Check(grid, "Team pings", "show_team_pings", _edit.ShowTeamPings, v => _edit.ShowTeamPings = v);
        _controls["show_team_pings"].TooltipText = "The marks your team places in the world. You can still place pings for your team when this is off.";
        Check(grid, "Objective markers", "show_objective_markers", _edit.ShowObjectiveMarkers, v => _edit.ShowObjectiveMarkers = v);
        _controls["show_objective_markers"].TooltipText = "The icons over objectives and active alarms in the world.";
        LayoutArea(grid, "Interaction prompt", "area_interaction", "Speak", "The list of actions near you and the Speak or Hack line. When this is off, the list shows only while you hold Use to choose from it.");
        LayoutArea(grid, "Co-op prompt", "area_coop", "Coop", "The icons for moves you can do with a teammate.");
        LayoutArea(grid, "Vision mode name", "area_vision", "Vision", "The name of the vision mode you have on, above your gadget. The original game does not show it.");
        LayoutArea(grid, "Chat", "area_chat", "Chat", "Incoming chat messages. Opening chat to type always shows it.");
        LayoutArea(grid, "Radar", "area_radar", "Radar", "The radar in the corner.");
        TelemetryDisplay(grid, "FPS display", "show_fps", _edit.FpsTelemetry, _edit.ShowFps, value => _edit.ShowFps = value);
        TelemetryDisplay(grid, "Network display", "show_net", _edit.NetworkTelemetry, _edit.ShowNet, value => _edit.ShowNet = value);
    }

    private void LayoutArea(GridContainer grid, string label, string key, string element, string help) =>
        Area(grid, label, key, HudAreas.Roles, () => HudAreas.Shown(_edit, element), v => HudAreas.Show(_edit, element, v), help);

    private void Area(GridContainer grid, string label, string key, string[] items, Func<string> get, Action<string> set, string help)
    {
        Choice(grid, label, key, items, get(), set);
        var picker = (OptionButton)_controls[key];
        picker.TooltipText = help;
        _hudAreaRows.Add(() => picker.Select(Array.IndexOf(items, get())));
    }

    /// <summary>The HUD editor edits the same visibility on its own tab: read it again when the page is shown.</summary>
    private Control FollowHudEditor(Control page)
    {
        page.VisibilityChanged += () =>
        {
            if (!page.IsVisibleInTree()) return;
            foreach (Action row in _hudAreaRows) row();
        };
        return page;
    }
}
