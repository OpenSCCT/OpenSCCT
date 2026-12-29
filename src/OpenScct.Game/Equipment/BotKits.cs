using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Equipment;

/// <summary>
/// The gadgets of a bot whose host chose none (an OpenSCCT addition, docs/AI.md "Varied kits"). Each match deals the
/// gadgets its rules allow among the bots of a side, so team mates carry different ones. Every bot keeps the thing its
/// side depends on: a spy his smoke to get away in, a merc his mines. Where beams lock the terminals every spy brings
/// chaff as well.
/// </summary>
public static class BotKits
{
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the random stream purpose of the deal, apart from the bots' own streams")]
    private const int DealPurpose = 81;

    private const string Smoke = "SBase.SGadSmokeGrenade";
    private const string Chaff = "SBase.SGadChaffeGrenade";

    // Smoke saves a spy more often than anything else he can throw. These stand in where the rules forbid it.
    private static readonly string[] s_smoke = [Smoke];
    private static readonly string[] s_escapes = ["SBase.SGadFlashBang", "SBase.SGadChaffeGrenade"];
    private static readonly string[] s_traps = ["SBase.SGadMultiMinesLauncher"];

    // With one slot a side of nothing but mine layers would be dull.
    private static readonly string[] s_onlyOne = ["SBase.SGadFragGrenade", "SBase.SGadMultiMinesLauncher"];

    /// <summary>
    /// The kit of bot <paramref name="number"/> (from 0) of a side with <paramref name="slots"/> gadget slots. The same
    /// match, side and number give the same kit, so a bot keeps it through its lives. With <paramref name="beams"/>
    /// (<see cref="BeamsLockTerminals"/>) a spy with three slots or more has chaff among his.
    /// </summary>
    public static ClassRef[] Deal(STeamInfo team, bool spy, int number, int slots, ulong matchSeed, bool beams = false)
    {
        ArgumentNullException.ThrowIfNull(team);
        ArgumentOutOfRangeException.ThrowIfNegative(number);
        List<ClassRef> core = [], deck = [];
        bool smoke = false;
        for (int o = 0; o < Loadouts.GadgetOptionCount(team); o++) smoke |= Loadouts.IsAllowed(team, o) && Is(team.ClassInventory[o], Smoke);
        string[] needed = spy ? smoke ? s_smoke : s_escapes : slots == 1 ? s_onlyOne : s_traps;
        for (int o = 0; o < Loadouts.GadgetOptionCount(team); o++)
        {
            if (!Loadouts.IsAllowed(team, o)) continue;
            ClassRef gadget = team.ClassInventory[o];
            bool isCore = Array.Exists(needed, n => Is(gadget, n));
            (isCore ? core : deck).Add(gadget);
        }

        var random = new SimRandom(matchSeed, spy ? 0 : 1, DealPurpose);
        Shuffle(core, random);
        Shuffle(deck, random);
        var kit = new List<ClassRef>();
        if (slots > 0 && core.Count > 0) kit.Add(core[number % core.Count]);
        int chaff = spy && beams && slots >= 3 ? deck.FindIndex(g => Is(g, Chaff)) : -1;
        if (chaff >= 0)
        {
            kit.Add(deck[chaff]);
            deck.RemoveAt(chaff);
        }

        int dealt = Math.Max(slots - kit.Count, 1);

        // Each bot takes the cards after those of the bot before it, round the deck.
        int start = number * dealt;
        for (int i = 0; i < deck.Count && kit.Count < slots; i++) kit.Add(deck[(start + i) % deck.Count]);
        foreach (ClassRef spare in core)
        {
            if (kit.Count < slots && !kit.Contains(spare)) kit.Add(spare);
        }

        return kit.ToArray();
    }

    /// <summary>An alarm of the map that a beam or a motion sensor sets off locks terminals.</summary>
    public static bool BeamsLockTerminals(Level level)
    {
        ArgumentNullException.ThrowIfNull(level);
        foreach (SAlarm alarm in level.AllActors<SAlarm>())
        {
            if (alarm.ObjectiveTriggersToLock.Count == 0 || alarm.Tag.IsNone) continue;
            foreach (SBasicGamePlayObject device in level.AllActors<SBasicGamePlayObject>())
                if (device is SLaserTrigger or SVolumetricSensor && device.Event == alarm.Tag) return true;
        }

        return false;
    }

    private static bool Is(ClassRef gadget, string path) => string.Equals(path, gadget.Path, StringComparison.OrdinalIgnoreCase);

    private static void Shuffle(List<ClassRef> cards, SimRandom random)
    {
        for (int i = cards.Count - 1; i > 0; i--)
        {
            int j = random.Rand(i + 1);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }
    }
}
