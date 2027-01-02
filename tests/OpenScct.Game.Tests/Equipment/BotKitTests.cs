using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core.Uc;
using OpenScct.Game.AI;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Game.Tests.AI;
using Xunit;

namespace OpenScct.Game.Tests.Equipment;

/// <summary>The gadgets a match deals its bots (<see cref="BotKits"/>).</summary>
[Collection(AiMatchCollection.Name)]
public sealed class BotKitTests
{
    private const string Mines = "SBase.SGadMultiMinesLauncher";
    private const string Smoke = "SBase.SGadSmokeGrenade";

    private static STeamInfo Side(bool spy) => spy ? new STeamAttaquant { bDisallowedInv = 0xff } : new STeamDefenseur { bDisallowedInv = 0xff };

    private static string[] Kit(STeamInfo team, bool spy, int number, ulong seed, int slots = 4, bool knows = false) =>
        BotKits.Deal(team, spy, number, slots, seed, knows: knows).Select(c => c.Path!).ToArray();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Team_mates_carry_different_gadgets_and_every_gadget_gets_its_turn(bool spy)
    {
        STeamInfo team = Side(spy);
        var seen = new HashSet<string>();
        var kits = new HashSet<string>();
        for (ulong seed = 1; seed <= 40; seed++)
        {
            string[] one = Kit(team, spy, 0, seed), two = Kit(team, spy, 1, seed);
            Assert.Equal(one, Kit(team, spy, 0, seed));
            foreach (string[] kit in new[] { one, two })
            {
                Assert.Equal(4, kit.Distinct().Count());
                // Every spy has smoke to get away in, and every merc has mines. The rest differs between mates.
                Assert.Contains(spy ? Smoke : Mines, kit);
                seen.UnionWith(kit);
            }

            Assert.Equal([spy ? Smoke : Mines], one.Intersect(two));
            kits.Add(string.Join('+', one.Order()));
        }

        string[] allowed = Enumerable.Range(0, Loadouts.GadgetOptionCount(team)).Where(o => Loadouts.IsAllowed(team, o))
            .Select(o => team.ClassInventory[o].Path!).ToArray();
        Assert.Equal(allowed.Order(), seen.Order());
        Assert.True(kits.Count > 5, $"only {kits.Count} kits in 40 matches");
    }

    /// <summary>A spy who is told where the mercs are has a flash-bang to get away with, and nothing that only finds them.</summary>
    [Fact]
    public void Spies_who_are_told_of_the_mercs_bring_flash_bangs_and_no_finders()
    {
        STeamInfo team = Side(spy: true);
        for (ulong seed = 1; seed <= 20; seed++)
            for (int n = 0; n < 2; n++)
            {
                string[] kit = Kit(team, true, n, seed, knows: true);
                Assert.Equal(4, kit.Distinct().Count());
                Assert.Contains(Smoke, kit);
                Assert.Contains("SBase.SGadFlashBang", kit);
                Assert.DoesNotContain("SBase.SGadHeartBeatSensor", kit);
                Assert.DoesNotContain("SBase.SSpyBulletLauncher", kit);
            }
    }

    /// <summary>Where beams lock the terminals every spy has chaff. The rest still differs between mates.</summary>
    [Fact]
    public void Spies_bring_chaff_where_beams_lock_the_terminals()
    {
        const string chaff = "SBase.SGadChaffeGrenade";
        STeamInfo team = Side(spy: true);
        for (ulong seed = 1; seed <= 20; seed++)
        {
            string[][] kits = Enumerable.Range(0, 2).Select(n => BotKits.Deal(team, true, n, 4, seed, beams: true).Select(c => c.Path!).ToArray()).ToArray();
            Assert.All(kits, kit => Assert.Equal(4, kit.Distinct().Count()));
            Assert.Equal(new[] { chaff, Smoke }, kits[0].Intersect(kits[1]).Order());
        }

        team.bDisallowedInv = (byte)(0xff & ~(1 << team.ClassInventory.ToList().FindIndex(c => c.Path == chaff)));
        Assert.DoesNotContain(chaff, BotKits.Deal(team, true, 0, 4, 5, beams: true).Select(c => c.Path!));
    }

    [Fact]
    public void A_deal_keeps_to_the_rules_and_the_slots()
    {
        STeamInfo mercs = Side(spy: false);
        int mines = mercs.ClassInventory.ToList().FindIndex(c => c.Path == Mines);
        mercs.bDisallowedInv = (byte)(0xff & ~(1 << mines));
        for (ulong seed = 1; seed <= 20; seed++) Assert.DoesNotContain(Mines, Kit(mercs, false, 0, seed));

        mercs.bDisallowedInv = (byte)(1 << mines);
        Assert.Equal([Mines], Kit(mercs, false, 3, 5));
        Assert.Empty(Kit(mercs, false, 0, 5, slots: 0));

        STeamInfo spies = Side(spy: true);
        int smoke = spies.ClassInventory.ToList().FindIndex(c => c.Path == Smoke);
        spies.bDisallowedInv = (byte)(0xff & ~(1 << smoke));
        for (ulong seed = 1; seed <= 20; seed++)
            Assert.Contains(Kit(spies, true, 0, seed), g => g is "SBase.SGadFlashBang" or "SBase.SGadChaffeGrenade");

        STeamInfo all = Side(spy: false);
        Assert.Equal([Mines, "SBase.SGadFragGrenade"], new[] { Kit(all, false, 0, 5, 1), Kit(all, false, 1, 5, 1) }.Select(k => Assert.Single(k)).OrderDescending());
    }

    [Fact]
    public void Bots_spawn_with_their_dealt_kit_unless_the_host_chose_one()
    {
        BotGear chosen = new(false, "", ["SBase.SGadGasMask", "SBase.SGadTazerLauncher"]);
        using BotScene s = BotScene.Start(spies: 2, mercs: 1, gear: chosen, variedKits: true);
        string[][] spies = s.Spies.Select(b => Carried(b.Pawn!)).ToArray();
        for (int i = 0; i < 2; i++)
        {
            SBasePawn pawn = s.Spies[i].Pawn!;
            string[] dealt = Kit(Loadouts.Team(pawn)!, true, i, 9, PawnInventory.TeamSlots(pawn), s.Spies[i].Difficulty.MercIntel > 0f);
            Assert.Equal(dealt.Order(), spies[i].Intersect(dealt).Order());
        }

        Assert.DoesNotContain(spies[0].Intersect(spies[1]), g => g is not ("SBase.SGadBomb" or Smoke or "SBase.SGadFlashBang"));
        Assert.All(chosen.Gadgets!, g => Assert.Contains(g, Carried(s.Merc.Pawn!)));
        Assert.DoesNotContain(Mines, Carried(s.Merc.Pawn!));
    }

    private static string[] Carried(SBasePawn pawn)
    {
        var held = new List<string>();
        for (SGadget? g = pawn.MyGadget; g is not null; g = g.MyGadget) held.Add(g.GetUcClass().Path);
        return held.ToArray();
    }
}
