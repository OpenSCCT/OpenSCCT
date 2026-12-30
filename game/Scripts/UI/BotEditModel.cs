using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Game.AI;
using OpenScct.Game.Equipment;
using OpenScct.Net.Cosmetics;
using OpenScct.Server.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// One bot being edited (docs/MENUS.md): its kit under a set of session rules, its look, and what is random about a
/// random one. The Customize bots page (<see cref="BotLineupModel"/>) and the Bot profiles page
/// (<see cref="BotLibraryModel"/>) say which bot it is. Godot-free: <see cref="BotEditorView"/> draws it.
/// </summary>
public abstract class BotEditModel
{
    /// <summary>The play styles in page order; the first leaves it to the match.</summary>
    public static IReadOnlyList<string> StyleNames { get; } = ["Automatic", "Patient", "Aggressive", "Support", "Scout"];

    /// <summary>What each of <see cref="StyleNames"/> does, shown under the choice (AiPersonality).</summary>
    public static IReadOnlyList<string> StyleNotes { get; } =
    [
        "The match picks a style for this bot.",
        "Holds its ground, works with teammates and wanders less.",
        "Presses the fight. Works alone more and uses fewer gadgets.",
        "Works with teammates and uses more gadgets. Less eager to fight.",
        "Explores the map more. Otherwise balanced.",
    ];

    // OpenSCCT's own call signs for Randomize.
    private static readonly string[] s_names =
    [
        "Falcon", "Marlin", "Copper", "Juniper", "Vector", "Onyx", "Tundra", "Saffron", "Cinder", "Halyard", "Mosaic", "Pylon",
        "Quill", "Rook", "Sable", "Talon", "Umber", "Vesper", "Willow", "Zephyr", "Anvil", "Bramble", "Cobalt", "Drift",
        "Ember", "Flint", "Gravel", "Harrier", "Indigo", "Jackdaw", "Kestrel", "Lantern", "Mercury", "Nimbus", "Osprey", "Pewter",
        "Quartz", "Ripple", "Slate", "Thistle", "Ursa", "Violet", "Wren", "Yarrow", "Basalt", "Cedar", "Dynamo", "Echo",
    ];

    // What Randomize gives when the skill is not locked: mostly the middle ones.
    private static readonly AiSkill[] s_skills = [AiSkill.Easy, AiSkill.Normal, AiSkill.Normal, AiSkill.Hard, AiSkill.Hard, AiSkill.Expert];

    /// <summary>The rules the kit is chosen under.</summary>
    public abstract LobbySetup Rules { get; }

    public abstract BotProfile Bot { get; }

    /// <summary>What Randomize leaves alone. The page puts the player's own here (<c>BotLockStore</c>).</summary>
    public BotLocks Locks { get; set; } = new();

    /// <summary>What a choice the rules leave out is marked with.</summary>
    public abstract string OffMark { get; }

    /// <summary>What an empty name field shows.</summary>
    public virtual string NameHint => UsualName(Bot);

    /// <summary>The line under the kit.</summary>
    public virtual string KitRule => "The session's rules decide what is allowed. A gadget that is off is replaced when the bot spawns.";

    /// <summary>Tells one edited bot from another: a text field is filled again when it changes.</summary>
    public abstract object? EditKey { get; }

    public event Action? Changed;

    public abstract void Set(BotProfile bot);

    protected void Notify() => Changed?.Invoke();

    public static string UsualName(BotProfile bot) => OnlineBotRoster.NameOf(bot.Team, bot.Number);

    public static string NameOf(BotProfile bot) => bot.Name.Length > 0 ? bot.Name : UsualName(bot);

    /// <summary>What is special about a bot, for its row in the list.</summary>
    public static string Describe(BotProfile bot)
    {
        var parts = new List<string>();
        if (bot.Name.Length > 0) parts.Add(UsualName(bot));
        if (bot.Skill is { } skill) parts.Add(OnlineBotRoster.SkillNames[(int)skill]);
        if (bot.Style is { } style) parts.Add(StyleNames[(int)style + 1]);
        if (!bot.Traits.IsEmpty) parts.Add("own traits");
        if (bot.Gear is not null) parts.Add("own kit");
        if (!bot.Look.IsDefault) parts.Add("cosmetics");
        return parts.Count == 0 ? "Default" : string.Join(", ", parts);
    }

    // ---- skill, style and traits ------------------------------------------------------------------------------------

    /// <summary>Where the trait's slider stands: as the host set it, else where the bot's skill and style put it.</summary>
    public int TraitOf(BotProfile bot, AiTrait trait)
    {
        ArgumentNullException.ThrowIfNull(bot);
        return bot.Traits.Value(trait, bot.Team, bot.Skill ?? Rules.BotSkill, bot.Style);
    }

    /// <summary>Sets a trait, or lets it follow the skill and the style again (null).</summary>
    public void SetTrait(AiTrait trait, int? value) => Set(Bot with { Traits = Bot.Traits.With(trait, value) });

    public void ResetTraits() => Set(Bot with { Traits = AiTraits.None });

    /// <summary>A skill fills the sliders that belong to it. The others stay as they are.</summary>
    public void ChooseSkill(AiSkill? skill) => Set(Bot with { Skill = skill, Traits = Without(AiTraits.FollowsSkill) });

    /// <summary>A play style fills the sliders that belong to it.</summary>
    public void ChooseStyle(AiStyle? style) => Set(Bot with { Style = style, Traits = Without(t => AiTraits.FollowsStyle(t, Bot.Team)) });

    private AiTraits Without(Predicate<AiTrait> filled)
    {
        AiTraits kept = Bot.Traits;
        for (int i = 0; i < AiTraits.Count; i++)
        {
            if (filled((AiTrait)i)) kept = kept.With((AiTrait)i, null);
        }

        return kept;
    }

    /// <summary>The gear picker for a bot under this session's rules, holding its kit (the usual one when it has none).</summary>
    public GearMenuModel Gear(BotProfile bot)
    {
        ArgumentNullException.ThrowIfNull(bot);
        var saved = new LoadoutSettings();
        string[] slots = saved.GadgetsOf(bot.Team == 0);
        IReadOnlyList<string> kit = bot.Gadgets.Count > 0 ? bot.Gadgets : Loadouts.BotKit(bot.Team == 0).Select(c => c.Path ?? "").ToArray();
        for (int i = 0; i < slots.Length; i++) slots[i] = i < kit.Count ? kit[i] : "";
        if (bot.Weapon.Length > 0) saved.MercWeapon = bot.Weapon;
        return GearMenuModel.ForLobby(bot.Team, Rules, saved, unrestricted: true)!;
    }

    public void ChooseGadget(int slot, string gadget)
    {
        GearMenuModel gear = Gear(Bot);
        gear.Choose(slot, gadget);
        Set(Bot with { GadgetText = string.Join('+', gear.Gadgets.Where(g => g.Length > 0)) });
    }

    /// <summary>Leaves the gadgets to the match, which deals each bot others.</summary>
    public void UseVariedGadgets() => Set(Bot with { GadgetText = string.Empty });

    public void ChooseWeapon(string weapon) => Set(Bot with { Weapon = weapon });

    /// <summary>The finishes that show on this bot: its clothes and light, and the gun it carries.</summary>
    public IReadOnlyList<CosmeticSlot> LookSlots => LookSlotsOf(Bot);

    private IReadOnlyList<CosmeticSlot> LookSlotsOf(BotProfile bot)
    {
        if (bot.Team == 0) return CosmeticCatalog.SlotsOf(CosmeticSide.Spy);
        CosmeticSlot[] worn = [CosmeticSlot.Body, CosmeticSlot.Headwear, CosmeticSlot.Light];
        return CosmeticCatalog.WeaponSlot(Gear(bot).ChosenWeapon) is { } gun ? [.. worn, gun] : worn;
    }

    public void Wear(CosmeticSlot slot, CosmeticItem? item) => Set(Bot with { Look = Bot.Look.With(slot, item) });

    /// <summary>
    /// What of the bot's own kit the rules replace when it spawns, in words. The choice itself is kept for sessions that
    /// allow it.
    /// </summary>
    public virtual IReadOnlyList<string> Replaced(BotProfile bot)
    {
        ArgumentNullException.ThrowIfNull(bot);
        GearMenuModel gear = Gear(bot);
        var lines = new List<string>();
        if (bot.Weapon.Length > 0 && !gear.IsAllowed(bot.Weapon))
        {
            lines.Add($"{GearMenuModel.NameOf(bot.Weapon)} is off in this session. The bot carries the {GearMenuModel.NameOf(gear.ChosenWeapon)} instead.");
        }

        string[] off = bot.Gadgets.Take(gear.Slots).Where(g => !gear.IsAllowed(g)).Select(GearMenuModel.NameOf).ToArray();
        if (off.Length > 0)
        {
            lines.Add($"{(off.Length < 3 ? string.Join(" and ", off) : string.Join(", ", off.SkipLast(1)) + " and " + off[^1])} {(off.Length == 1 ? "is" : "are")} off in this session. The bot gets what is allowed instead.");
        }

        return lines;
    }

    /// <summary>
    /// <paramref name="before"/> with everything that is not locked drawn anew: a name nobody has, a style, traits that suit
    /// it, a kit within the rules and a look. The skill starts locked.
    /// </summary>
    protected BotProfile RandomBot(BotProfile before, IEnumerable<string> takenNames, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(before);
        BotProfile bot = before;
        if (!Locks[BotLock.Name])
        {
            var taken = takenNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
            string[] names = s_names.Where(n => !taken.Contains(n)).ToArray();
            if (names.Length > 0) bot = bot with { Name = names[random.Next(names.Length)] };
        }

        if (!Locks[BotLock.Skill]) bot = bot with { Skill = s_skills[random.Next(s_skills.Length)] };
        if (!Locks[BotLock.Style]) bot = bot with { Style = (AiStyle)random.Next(StyleNames.Count - 1) };
        bot = bot with { Traits = BotTraitDraw.Draw(bot.Traits, bot.Team, bot.Skill ?? Rules.BotSkill, bot.Style, t => Locks[t], random) };

        GearMenuModel gear = Gear(new BotProfile(before.Team, before.Number));
        if (!Locks[BotLock.Gadgets])
        {
            string[] allowed = gear.Options.Where(gear.IsAllowed).ToArray();
            random.Shuffle(allowed);
            bot = bot with { GadgetText = string.Join('+', allowed.Take(gear.Slots)) };
        }

        if (!Locks[BotLock.Weapon])
        {
            string[] weapons = gear.Weapons.Where(gear.IsAllowed).ToArray();
            bot = bot with { Weapon = weapons.Length > 0 ? weapons[random.Next(weapons.Length)] : string.Empty };
        }

        CosmeticLook look = bot.Look;
        foreach (CosmeticSlot part in CosmeticCatalog.SlotsOf(bot.Side))
        {
            if (!Locks[part]) look = look.With(part, null);
        }

        foreach (CosmeticSlot part in LookSlotsOf(bot).Where(part => !Locks[part]))
        {
            CosmeticItem?[] items = [.. CosmeticCatalog.For(bot.Side, part)];
            // The usual balaclava is as good a choice as the others.
            if (part == CosmeticSlot.Headwear) items = [null, .. items];
            if (items.Length > 0) look = look.With(part, items[random.Next(items.Length)]);
        }

        return bot with { Look = look };
    }
}
