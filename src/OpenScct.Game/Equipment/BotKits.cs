using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Equipment;

/// <summary>
/// The gadgets of a bot whose host chose none (an OpenSCCT addition, docs/AI.md "Varied kits"). Every spy gets an
/// escape gadget and every merc a trap where the rules allow it.
/// </summary>
public static class BotKits
{
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the random stream purpose of the deal, apart from the bots' own streams")]
    private const int DealPurpose = 81;

    private const string Smoke = "SBase.SGadSmokeGrenade";
    private const string Chaff = "SBase.SGadChaffeGrenade";
    private const string Flash = "SBase.SGadFlashBang";

    // Smoke saves a spy more often than any other gadget. These stand in where the rules forbid it.
    private static readonly string[] s_smoke = [Smoke];
    private static readonly string[] s_escapes = ["SBase.SGadFlashBang", "SBase.SGadChaffeGrenade"];
    private static readonly string[] s_finders = ["SBase.SGadHeartBeatSensor", "SBase.SSpyBulletLauncher"];
    private static readonly string[] s_traps = ["SBase.SGadMultiMinesLauncher"];

    // With one slot, a side that only lays mines would be dull.
    private static readonly string[] s_onlyOne = ["SBase.SGadFragGrenade", "SBase.SGadMultiMinesLauncher"];

    /// <summary>
    /// The kit of bot <paramref name="number"/> (from 0) of a side. The same match, side and number give the same kit.
    /// </summary>
    public static ClassRef[] Deal(STeamInfo team, bool spy, int number, int slots, ulong matchSeed, bool beams = false, bool knows = false)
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
            // These only find mercs, which this spy is told anyway.
            if (knows && slots > 1 && Array.Exists(s_finders, n => Is(gadget, n))) continue;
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

        int flash = knows && kit.Count < slots ? deck.FindIndex(g => Is(g, Flash)) : -1;
        if (flash >= 0)
        {
            kit.Add(deck[flash]);
            deck.RemoveAt(flash);
        }

        int dealt = Math.Max(slots - kit.Count, 1);

        // Each bot takes the next cards after the previous bot's, round the deck.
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
