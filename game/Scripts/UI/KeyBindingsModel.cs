using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.Play.Session;

namespace OpenScctGame.UI;

/// <summary>A bound key: UE2 name without IK_, command line and shown name (<see cref="BindingLabels"/>).</summary>
public sealed record KeyBindingRow(string Key, string Command, string Label);

/// <summary>The options' view of a side's key layout (OpenScctGame.Controls.InputBindings).</summary>
public sealed class KeyBindingsModel
{
    private OpenScctGame.Controls.InputBindings _bindings;

    public KeyBindingsModel(PlaySide side, bool staged = false, bool? shared = null, bool defaults = false)
    {
        Side = side;
        _bindings = OpenScctGame.Controls.InputBindings.Load(side, null, seedInputMap: false, sharedOverride: shared, draft: staged, defaults: defaults);
        if (staged) Draft = new ActionBindingDraft(_bindings.Layout);
    }

    public ActionBindingDraft? Draft { get; }
    public bool Commit() => Draft is null || _bindings.SaveDraft(Draft.Layout);
    private OpenScctGame.Controls.KeyLayout Layout => Draft?.Layout ?? _bindings.Layout;
    public PlaySide Side { get; }

    /// <summary>Where the layout came from (an ini path, or "built-in").</summary>
    public string Source => _bindings.Source;

    /// <summary>Bound keys without the mouse axes, in the original list's order, others last by name.</summary>
    public List<KeyBindingRow> Rows()
    {
        var rows = new List<KeyBindingRow>();
        foreach ((string key, string command) in Layout.Bindings)
        {
            if (command.Length > 0 && !command.StartsWith("Axis ", StringComparison.OrdinalIgnoreCase))
            {
                rows.Add(new KeyBindingRow(key, command, LabelOf(command)));
            }
        }

        rows.Sort((a, b) =>
        {
            int c = BindingLabels.Order(a.Command).CompareTo(BindingLabels.Order(b.Command));
            if (c == 0)
            {
                c = string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase);
            }

            return c != 0 ? c : string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
        });
        return rows;
    }

    /// <summary>The English name of a binding (<see cref="BindingLabels"/>).</summary>
    public static string LabelOf(string command) =>
        BindingLabels.Label(command, (section, key) => UiStyle.Assets?.Localize("GUI", section, key, "") is { Length: > 0 } s ? s : null);

    /// <summary>
    /// What a controller button can do on this side: nothing, the menu, or a bound key's action. Leaves out the other
    /// team's actions unless <paramref name="otherTeam"/> is set, to name a saved choice.
    /// </summary>
    public List<(string Action, string Label)> PadChoices(bool otherTeam = false, PlaySide? forSide = null, string wheelMode = "Gadget")
    {
        PlaySide role = forSide ?? Side;
        var choices = new List<(string Action, string Label)>
        {
            ("", "(nothing)"),
            (ControlActions.PadPrefix + "menu", "Menu"),
        };
        // The controller itself holds the sensitivity clutches (rl:input.clutch). The second is for mercs only.
        choices.Add((OpenScctGame.Options.PadSettings.ClutchOneAction, "Hold to modify sensitivity"));
        if (role == PlaySide.Merc || otherTeam)
        {
            choices.Add((OpenScctGame.Options.PadSettings.ClutchTwoAction, "Second held sensitivity modifier"));
        }
        if (role == PlaySide.Spy || otherTeam)
        {
            choices.Add((OpenScctGame.Options.PadSettings.WallLaserAction, "Back to wall / weapon laser"));
            choices.Add((OpenScctGame.Options.PadSettings.SpyFireAction, "Fire / tap to quick-use slot 1"));
            choices.Add((OpenScctGame.Options.PadSettings.SpyGadgetAction, "Use gadget / tap slot 2"));
            choices.Add((OpenScctGame.Options.PadSettings.LongRollAction, "Long roll / camera back"));
        }
        if (role == PlaySide.Merc || otherTeam)
            choices.Add((OpenScctGame.Options.PadSettings.MercGadgetAction, "Use gadget / scoped hold breath"));
        choices.Add((OpenScctGame.Options.PadSettings.CrouchAction, "Crouch / leave camera"));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "", ControlActions.PadPrefix + "menu", OpenScctGame.Options.PadSettings.ClutchOneAction,
            OpenScctGame.Options.PadSettings.ClutchTwoAction, OpenScctGame.Options.PadSettings.WallLaserAction,
        };
        foreach (ControlAction action in otherTeam ? ControlActions.All : ControlActions.ForRole(role == PlaySide.Merc, wheelMode))
            if (ControlActions.Direct(action) && seen.Add(ControlActions.PadPrefix + action.Id)) choices.Add((ControlActions.PadPrefix + action.Id, action.Label));

        // Keep saved choices of the older kind. They press a whole key binding instead of a single action.
        foreach (KeyBindingRow row in otherTeam ? Rows().OrderBy(r => r.Key, StringComparer.OrdinalIgnoreCase) : Enumerable.Empty<KeyBindingRow>())
        {
            if (!otherTeam && (!UsedBy(row.Command, role) || !Layout.Expanded(row.Command).Any(p => ControlActions.ForRole(role == PlaySide.Merc, wheelMode).Any(a => a.Matches(p))))) continue;
            foreach (var a in Layout.Resolve(row.Key))
            {
                if (a.Kind == OpenScctGame.Controls.KeyActionKind.Axis) continue;
                string label = string.Join(" / ", Layout.Expanded(row.Command).Select(p =>
                    ControlActions.ForRole(role == PlaySide.Merc, wheelMode).FirstOrDefault(c => c.Matches(p))?.Label ??
                    (ControlActions.All.Any(c => c.Matches(p)) ? null : p)).Where(p => p is not null).Distinct());
                if (label.Length == 0) label = "Other role actions";
                if (seen.Add(a.Name)) choices.Add((a.Name, "Keyboard-linked: " + label));
            }
        }

        return choices;
    }

    /// <summary>Key list commands only spies have (Reloaded's spy-only pad binds, rl:input.padbinds).</summary>
    public static readonly string[] SpyOnly = ["HackComm", "PrevStickyCam", "Btw", "PerformCoopMvt", "ChangeSpeed"];

    /// <summary>Key list commands only mercs have (Reloaded's merc-only pad binds, rl:input.padbinds).</summary>
    public static readonly string[] MercOnly = ["ROF"];

    /// <summary>Whether <paramref name="side"/> uses the key list command <paramref name="command"/>.</summary>
    public static bool UsedBy(string command, PlaySide side)
    {
        string[] other = side == PlaySide.Merc ? SpyOnly : MercOnly;
        return Array.FindIndex(other, c => string.Equals(c, command.Trim(), StringComparison.OrdinalIgnoreCase)) < 0;
    }

    public string? CommandOf(string key) => Layout.Bindings.TryGetValue(key, out string? c) ? c : null;

    /// <summary>The UE2 key name of a key or mouse button press, or null.</summary>
    public static string? KeyOf(InputEvent e) => OpenScctGame.Controls.GodotKeys.ToIk(e);

    /// <summary>Moves a command to another key. If that key had a command the two swap.</summary>
    public void Rebind(string oldKey, string newKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(oldKey);
        ArgumentException.ThrowIfNullOrEmpty(newKey);
        if (string.Equals(oldKey, newKey, StringComparison.OrdinalIgnoreCase) || CommandOf(oldKey) is not { Length: > 0 } command)
        {
            return;
        }

        string displaced = CommandOf(newKey) ?? "";
        if (displaced.StartsWith("Axis ", StringComparison.OrdinalIgnoreCase))
        {
            displaced = "";
        }

        if (Draft is not null)
        {
            Draft.Layout.Bind(newKey, command);
            Draft.Layout.Bind(oldKey, displaced);
            return;
        }
        _bindings = _bindings.Rebind(newKey, command);
        _bindings = _bindings.Rebind(oldKey, displaced);
    }
}
