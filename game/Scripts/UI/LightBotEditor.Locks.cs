using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Net.Cosmetics;

namespace OpenScctGame.UI;

/// <summary>
/// The padlocks of the bot editor: one beside each row and each trait. What is locked stays as it is when the bot is
/// randomized. L, or X on a controller, locks what is lit without going to its padlock.
/// </summary>
public partial class LightBotEditor
{
    private sealed record Padlock(Control Row, BotLockButton Button, Func<bool?> Held);

    private readonly List<Padlock> _locks = [], _traitLocks = [];
    private BotLockButton? _allTraits;
    private LightButton? _unlockAll;

    /// <summary>The button that opens every lock, put where <paramref name="add"/> puts a button of that name, text and press.</summary>
    public void UnlockAction(Func<string, string, Action, LightButton> add)
    {
        ArgumentNullException.ThrowIfNull(add);
        _unlockAll = add("UnlockBot", "Unlock all", () =>
        {
            // It is of no use now, so the button beside it takes the focus.
            LightButton[] beside = [.. _unlockAll!.GetParent().GetChildren().OfType<LightButton>().Where(b => b.Visible && !b.Disabled)];
            beside[Math.Max(0, Array.IndexOf(beside, _unlockAll) - 1)].GrabFocus();
            _model.Locks.Clear();
        });
        _unlockAll.TooltipText = "Opens every padlock. Randomize then changes everything.";
        ShowLocks();
    }

    public override void _EnterTree()
    {
        _model.Locks.Changed += ShowLocks;
        ShowLocks();
    }

    public override void _ExitTree() => _model.Locks.Changed -= ShowLocks;

    /// <summary><paramref name="row"/> with its padlock at the right.</summary>
    private HBoxContainer Locked(Control row, string name, string what, Func<bool?> held, Action toggle)
    {
        var line = new HBoxContainer { Name = name + "Line" };
        line.AddThemeConstantOverride("separation", 3);
        row.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var padlock = new BotLockButton(name, what, toggle);
        padlock.Fit(_compact);
        line.AddChild(row);
        line.AddChild(padlock);
        _locks.Add(new Padlock(row, padlock, held));
        return line;
    }

    private HBoxContainer Locked(LightOptionRow row, string what, BotLock which) =>
        Locked(row, "Lock" + which, what, () => _model.Locks[which], () => _model.Locks.Toggle(which));

    /// <summary>The finish that stands in a look row now. Its padlock follows it.</summary>
    private HBoxContainer LockedLook(LightOptionRow row, int at)
    {
        BotLock Which() => BotLocks.Of(at < _model.LookSlots.Count ? _model.LookSlots[at] : CosmeticSlot.Body);
        return Locked(row, "LockLook" + (at + 1), "this", () => _model.Locks[Which()], () => _model.Locks.Toggle(Which()));
    }

    private void LockTrait(TraitSlider row, HBoxContainer words)
    {
        var padlock = new BotLockButton("LockTrait" + row.Trait.Trait, row.Trait.Name.ToLowerInvariant(), () => _model.Locks.Toggle(row.Trait.Trait));
        padlock.FocusEntered += () =>
        {
            _litTrait = row;
            RevealTrait();
            TellTrait();
        };
        words.AddChild(padlock);
        _traitLocks.Add(new Padlock(row.Slider, padlock, () => _model.Locks[row.Trait.Trait]));
    }

    /// <summary>Shows or hides a row together with its padlock.</summary>
    private void Show(LightOptionRow row, bool shown)
    {
        row.Visible = shown;
        if (row.GetParent() is HBoxContainer line) line.Visible = shown;
    }

    private void ShowLocks()
    {
        foreach (Padlock padlock in _locks.Concat(_traitLocks)) padlock.Button.Show(padlock.Held());
        _allTraits?.Show(_model.Locks.Traits(_model.Bot.Team));
        if (_unlockAll is not null) _unlockAll.Disabled = !_model.Locks.Any;
    }

    /// <summary>Left and Right move a slider, so the padlocks of the traits stand under the one in the heading, each with its slider at the left.</summary>
    private void LinkTraitLocks()
    {
        Control above = _allTraits!;
        foreach ((TraitSlider row, Padlock padlock) in _sliders.Zip(_traitLocks))
        {
            if (!row.Setting.Panel.Visible) continue;
            LightWindow.Link(above, padlock.Button);
            padlock.Button.FocusNeighborLeft = padlock.Button.GetPathTo(row.Slider);
            above = padlock.Button;
        }
    }

    private void FitLocks(bool compact)
    {
        foreach (Padlock padlock in _locks.Concat(_traitLocks)) padlock.Button.Fit(compact);
        // A trait's row keeps its height.
        foreach (Padlock padlock in _traitLocks) padlock.Button.CustomMinimumSize = new Vector2(compact ? 26f : 32f, compact ? 20f : 24f);
        _allTraits!.Fit(compact);
    }

    public override void _Input(InputEvent @event)
    {
        bool key = @event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.L } pressed && !pressed.IsCommandOrControlPressed() && !pressed.AltPressed;
        if (!key && @event is not InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.X } || !IsVisibleInTree()) return;
        if (GetViewport().GuiGetFocusOwner() is not { } focus || !IsAncestorOf(focus) || key && focus is LineEdit) return;
        if (_locks.Concat(_traitLocks).FirstOrDefault(l => l.Row == focus) is not { } padlock) return;
        padlock.Button.EmitSignal(BaseButton.SignalName.Pressed);
        GetViewport().SetInputAsHandled();
    }
}
