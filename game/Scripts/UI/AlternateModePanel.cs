using System;
using System.Collections.Generic;
using System.Numerics;
using Godot;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;
using OpenScct.Server.Online;
using Vector2 = Godot.Vector2;

namespace OpenScctGame.UI;

/// <summary>
/// Enhanced 4.0's Alternate Mode page (GUI.AlternateModeSettings; spec/game/lobby-and-match-creation.md "Alternate
/// Mode"; docs/MENUS.md): the spies' abilities, their gadget options and "Number of gadgets" on the left, the mercs'
/// on the right, and the cinematic camera. The host edits it (from Create Session, or the lobby's "Alternate" button)
/// and OK hands the values back; for everyone else it is read only. "Number of gadgets" is 0 to 4, and no more than
/// the gadgets left allowed when four or fewer are.
/// </summary>
public partial class AlternateModePanel : Control
{
    private readonly bool _editable;
    private readonly Action<AlternateRules>? _ok;
    private readonly Dictionary<AlternateAbility, CheckBox> _abilities = new();
    private readonly CheckBox[,] _gadgets = new CheckBox[2, STeamAttaquant.GadgetOptions];
    private readonly SpinBox[] _slots = new SpinBox[2];
    private AlternateRules _rules;
    private readonly AlternateRules _original;
    private readonly Dictionary<Control, FocusModeEnum> _backgroundFocus = new();
    private Control? _previousFocus;

    /// <param name="rules">The values the page opens with.</param>
    /// <param name="editable">The host may change them (OK then gives them back through <paramref name="ok"/>).</param>
    public AlternateModePanel(AlternateRules rules, bool editable, Action<AlternateRules>? ok)
    {
        _rules = rules;
        _original = rules;
        _editable = editable;
        _ok = ok;
        Name = "AlternateMode";
    }

    /// <summary>The values as the page shows them now.</summary>
    public AlternateRules Rules => _rules;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Theme = UiStyle.MenuTheme;
        OpenLight();
    }

    public override void _Process(double delta) => FitPanel();

    private void FitPanel()
    {
    }

    public override void _ExitTree()
    {
        foreach (var entry in _backgroundFocus)
            if (IsInstanceValid(entry.Key)) entry.Key.FocusMode = entry.Value;
        if (IsInstanceValid(_previousFocus) && _previousFocus!.IsVisibleInTree()) _previousFocus.GrabFocus();
    }

    /// <summary>Shows other values (a client's page follows the host's setup).</summary>
    public void ShowRules(AlternateRules rules)
    {
        _rules = rules;
        if (_window is not null)
        {
            RefreshLight();
            return;
        }

        foreach ((AlternateAbility a, CheckBox box) in _abilities)
        {
            box.SetPressedNoSignal(rules.Has(a));
        }
        for (int team = 0; team < 2; team++)
        {
            for (int g = 0; g < STeamAttaquant.GadgetOptions; g++)
            {
                _gadgets[team, g]?.SetPressedNoSignal(rules.GadgetAllowed(team, g));
            }

            if (_slots[team] is { } spin)
            {
                int allowed = team == 0 ? rules.AvailableSpyGadgets : BitOperations.PopCount(rules.MercGadgets);
                spin.MaxValue = Math.Min(AlternateRules.MaxGadgetCount, allowed);
                spin.SetValueNoSignal(team == 0 ? rules.SpyGadgetCount : rules.MercGadgetCount);
            }
        }
    }

    private CheckBox Check(string caption, string name) => new()
    {
        Name = name, Text = caption, Disabled = !_editable, FocusMode = _editable ? FocusModeEnum.All : FocusModeEnum.None,
        CustomMinimumSize = new Vector2(0, 32),
    };

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        GetViewport().SetInputAsHandled();
        RequestClose();
    }

    private void RequestClose()
    {
        if (_editable && _rules != _original)
            ConfirmBox.Open(this, new ConfirmBox
            {
                Question = "Discard unapplied alternate rules?", YesCaption = "Discard",
                NoCaption = "Keep editing", Yes = QueueFree,
            });
        else QueueFree();
    }

    private void Change(AlternateRules next)
    {
        if (!_editable)
        {
            ShowRules(_rules);
            return;
        }

        ShowRules(next.Clamped());
    }

    private void Accept()
    {
        _ok?.Invoke(_rules.Clamped());
        QueueFree();
    }
}
