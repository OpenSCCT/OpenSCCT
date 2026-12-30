using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Game.AI;
using OpenScct.Net.Cosmetics;

namespace OpenScctGame.UI;

/// <summary>What Randomize can be kept from, besides the single traits. The names are saved.</summary>
public enum BotLock
{
    Name,
    Skill,
    Style,
    Weapon,
    Gadgets,
    Suit,
    Headwear,
    Light,

    /// <summary>The finish of the weapon, whichever one the bot carries.</summary>
    Finish,
    Laser,
}

/// <summary>
/// What Randomize leaves alone in the bot editor (docs/MENUS.md, "Randomize and locks"). The player's own preference: it is no
/// part of a bot, of its code or of what a server gets. Skill starts locked. Godot-free: <c>BotLockStore</c> keeps it.
/// </summary>
public sealed class BotLocks
{
    private const string TraitPrefix = "Trait.";

    private readonly HashSet<string> _held;

    public BotLocks() : this([nameof(BotLock.Skill)]) { }

    private BotLocks(IEnumerable<string> held) => _held = new(held, StringComparer.Ordinal);

    public event Action? Changed;

    public bool Any => _held.Count > 0;

    public bool this[BotLock what] => _held.Contains(what.ToString());

    public bool this[AiTrait trait] => _held.Contains(TraitPrefix + trait);

    public bool this[CosmeticSlot slot] => this[Of(slot)];

    /// <summary>How many of the traits a side has are locked: none, all of them, or some (null).</summary>
    public bool? Traits(int team)
    {
        int held = 0, all = 0;
        foreach (BotTraitRow row in BotTraitRow.Of(team))
        {
            all++;
            if (this[row.Trait]) held++;
        }

        return held == 0 ? false : held == all ? true : null;
    }

    public static BotLock Of(CosmeticSlot slot) => slot switch
    {
        CosmeticSlot.Body => BotLock.Suit,
        CosmeticSlot.Headwear => BotLock.Headwear,
        CosmeticSlot.Light => BotLock.Light,
        CosmeticSlot.Laser => BotLock.Laser,
        _ => BotLock.Finish,
    };

    public void Toggle(BotLock what) => Toggle(what.ToString());

    public void Toggle(AiTrait trait) => Toggle(TraitPrefix + trait);

    /// <summary>Locks every trait, or unlocks them when a side's traits are all locked.</summary>
    public void ToggleTraits(int team)
    {
        bool hold = Traits(team) != true;
        foreach (AiTrait trait in Enum.GetValues<AiTrait>())
        {
            if (hold) _held.Add(TraitPrefix + trait);
            else _held.Remove(TraitPrefix + trait);
        }

        Changed?.Invoke();
    }

    public void Clear()
    {
        if (!Any) return;
        _held.Clear();
        Changed?.Invoke();
    }

    public string ToText() => string.Join(' ', _held.Order(StringComparer.Ordinal));

    /// <summary>Reads <see cref="ToText"/>. Names this version does not know are left out; null is the starting state.</summary>
    public static BotLocks Parse(string? text)
    {
        if (text is null) return new BotLocks();
        var known = Enum.GetNames<BotLock>().Concat(Enum.GetNames<AiTrait>().Select(t => TraitPrefix + t)).ToHashSet(StringComparer.Ordinal);
        return new BotLocks(text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(known.Contains));
    }

    private void Toggle(string what)
    {
        if (!_held.Remove(what)) _held.Add(what);
        Changed?.Invoke();
    }
}
