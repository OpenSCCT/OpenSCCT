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
/// The Customize bots page's draft (docs/MENUS.md): the bots the setup asks for on each side, plus any customized one
/// beyond them, and the kit rules of the gear picker for the selected bot. Godot-free: <see cref="BotLineupPanel"/>
/// draws it.
/// </summary>
public sealed class BotLineupModel
{
    /// <summary>The play styles in page order; the first leaves it to the match.</summary>
    public static IReadOnlyList<string> StyleNames { get; } = ["Automatic", "Patient", "Aggressive", "Support", "Scout"];

    // OpenSCCT's own call signs for Randomize.
    private static readonly string[] s_names =
    [
        "Falcon", "Marlin", "Copper", "Juniper", "Vector", "Onyx", "Tundra", "Saffron", "Cinder", "Halyard", "Mosaic", "Pylon",
        "Quill", "Rook", "Sable", "Talon", "Umber", "Vesper", "Willow", "Zephyr", "Anvil", "Bramble", "Cobalt", "Drift",
        "Ember", "Flint", "Gravel", "Harrier", "Indigo", "Jackdaw", "Kestrel", "Lantern", "Mercury", "Nimbus", "Osprey", "Pewter",
        "Quartz", "Ripple", "Slate", "Thistle", "Ursa", "Violet", "Wren", "Yarrow", "Basalt", "Cedar", "Dynamo", "Echo",
    ];

    // The gadgets the AI has a use for (src/OpenScct.Game/AI). It carries any other without using it.
    private static readonly string[] s_used =
    [
        "SBase.SGadSmokeGrenade", "SBase.SGadStickyCam", "SBase.SGadChaffeGrenade", "SBase.SGadFlashBang", "SBase.SGadHeartBeatSensor",
        "SBase.SGadFragGrenade", "SBase.SGadMultiMinesLauncher", "SBase.SGadMultiPresDetectorLauncher", "SBase.SGadGasMask",
    ];

    private readonly LobbySetup _setup;

    public BotLineupModel(BotLineup lineup, LobbySetup setup, int spies, int mercs)
    {
        ArgumentNullException.ThrowIfNull(lineup);
        ArgumentNullException.ThrowIfNull(setup);
        _setup = setup;
        Original = Lineup = lineup;
        (int wantSpies, int wantMercs) = OnlineBotRoster.Wanted(setup, spies, mercs, setup.MaxPlayers);
        Slots = [.. Side(0, wantSpies), .. Side(1, wantMercs)];
        Selected = Slots[0];

        // One bot of each side can always be prepared, also while the session has none.
        IEnumerable<(byte, int)> Side(byte team, int wanted)
        {
            int last = lineup.Customized.Where(b => b.Team == team).Select(b => b.Number).DefaultIfEmpty(1).Max();
            return Enumerable.Range(1, Math.Max(wanted, last)).Select(n => (team, n));
        }
    }

    public BotLineup Original { get; }

    public BotLineup Lineup { get; private set; }

    public bool IsChanged => !Lineup.Equals(Original);

    public IReadOnlyList<(byte Team, int Number)> Slots { get; }

    public (byte Team, int Number) Selected { get; private set; }

    public BotProfile Bot => Lineup[Selected.Team, Selected.Number];

    public event Action? Changed;

    public void Select((byte Team, int Number) slot)
    {
        if (Slots.Contains(slot) && slot != Selected)
        {
            Selected = slot;
            Changed?.Invoke();
        }
    }

    public void Set(BotProfile bot)
    {
        Lineup = Lineup.With(bot);
        Changed?.Invoke();
    }

    public static bool IsUsed(string gadget) => s_used.Contains(gadget, StringComparer.OrdinalIgnoreCase);

    public static string UsualName(BotProfile bot) => OnlineBotRoster.NameOf(bot.Team, bot.Number);

    public static string NameOf(BotProfile bot) => bot.Name.Length > 0 ? bot.Name : UsualName(bot);

    /// <summary>What is special about a bot, for its row in the list.</summary>
    public static string Describe(BotProfile bot)
    {
        var parts = new List<string>();
        if (bot.Name.Length > 0) parts.Add(UsualName(bot));
        if (bot.Skill is { } skill) parts.Add(OnlineBotRoster.SkillNames[(int)skill]);
        if (bot.Style is { } style) parts.Add(StyleNames[(int)style + 1]);
        if (bot.Gear is not null) parts.Add("own kit");
        if (!bot.Look.IsDefault) parts.Add("cosmetics");
        return parts.Count == 0 ? "Default" : string.Join(", ", parts);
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
        return GearMenuModel.ForLobby(bot.Team, _setup, saved, unrestricted: true)!;
    }

    public void ChooseGadget(int slot, string gadget)
    {
        GearMenuModel gear = Gear(Bot);
        gear.Choose(slot, gadget);
        Set(Bot with { GadgetText = string.Join('+', gear.Gadgets.Where(g => g.Length > 0)) });
    }

    public void UseUsualGadgets() => Set(Bot with { GadgetText = string.Empty });

    public void ChooseWeapon(string weapon) => Set(Bot with { Weapon = weapon });

    /// <summary>The finishes that show on this bot: its clothes and light, and the gun it carries.</summary>
    public IReadOnlyList<CosmeticSlot> LookSlots => Bot.Team == 0
        ? [CosmeticSlot.Body, CosmeticSlot.Light, CosmeticSlot.Pistol]
        : CosmeticCatalog.WeaponSlot(Gear(Bot).ChosenWeapon) is { } gun ? [CosmeticSlot.Body, CosmeticSlot.Light, gun] : [CosmeticSlot.Body, CosmeticSlot.Light];

    public void Wear(CosmeticSlot slot, CosmeticItem? item) => Set(Bot with { Look = Bot.Look.With(slot, item) });

    public void Reset() => Set(new BotProfile(Selected.Team, Selected.Number));

    public void ResetAll()
    {
        Lineup = BotLineup.Empty;
        Changed?.Invoke();
    }

    /// <summary>A new name, skill left alone, and a random style, look and kit within this session's rules.</summary>
    public void Randomize(Random random)
    {
        Lineup = Lineup.With(RandomBot(Selected, random));
        Changed?.Invoke();
    }

    public void RandomizeAll(Random random)
    {
        foreach ((byte Team, int Number) slot in Slots) Lineup = Lineup.With(RandomBot(slot, random));
        Changed?.Invoke();
    }

    private BotProfile RandomBot((byte Team, int Number) slot, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        BotProfile before = Lineup[slot.Team, slot.Number];
        var taken = Lineup.Customized.Select(b => b.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] names = s_names.Where(n => !taken.Contains(n)).ToArray();
        GearMenuModel gear = Gear(new BotProfile(slot.Team, slot.Number));

        // Half the kit is what the AI plays with, so a random bot is never a useless one.
        string[] allowed = gear.Options.Where(gear.IsAllowed).ToArray();
        random.Shuffle(allowed);
        string[] useful = allowed.Where(IsUsed).Take((gear.Slots + 1) / 2).ToArray();
        string[] kit = useful.Concat(allowed.Except(useful)).Take(gear.Slots).ToArray();
        string[] weapons = gear.Weapons.Where(gear.IsAllowed).ToArray();
        var bot = new BotProfile(slot.Team, slot.Number)
        {
            Name = names.Length > 0 ? names[random.Next(names.Length)] : before.Name,
            Skill = before.Skill,
            Style = (AiStyle)random.Next(StyleNames.Count - 1),
            GadgetText = string.Join('+', kit),
            Weapon = weapons.Length > 0 ? weapons[random.Next(weapons.Length)] : string.Empty,
        };
        CosmeticSlot[] worn = slot.Team == 0 ? [CosmeticSlot.Body, CosmeticSlot.Light, CosmeticSlot.Pistol]
            : CosmeticCatalog.WeaponSlot(bot.Weapon) is { } gun ? [CosmeticSlot.Body, CosmeticSlot.Light, gun] : [CosmeticSlot.Body, CosmeticSlot.Light];
        CosmeticLook look = CosmeticLook.Default;
        foreach (CosmeticSlot part in worn)
        {
            CosmeticItem[] items = CosmeticCatalog.For(bot.Side, part).ToArray();
            if (items.Length > 0) look = look.With(part, items[random.Next(items.Length)]);
        }

        return bot with { Look = look };
    }
}
