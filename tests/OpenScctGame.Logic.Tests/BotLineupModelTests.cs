using System;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Equipment;
using OpenScct.Net.Cosmetics;
using OpenScct.Server.Online;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

/// <summary>The Customize bots page's rules.</summary>
public sealed class BotLineupModelTests
{
    private static readonly LobbySetup Setup = new() { Bots = BotFill.Custom, SpyBots = 2, MercBots = 3, MaxPlayers = 8 };

    [Fact]
    public void The_list_has_exactly_the_sessions_bots()
    {
        Assert.Equal(5, new BotLineupModel(BotLineup.Empty, Setup, 1, 0).Slots.Count);

        // The report: two merc bots set up, then a session with one.
        BotLineup lineup = BotLineup.Empty.With(new BotProfile(1, 1) { Name = "One" }).With(new BotProfile(1, 2) { Name = "Two" });
        LobbySetup oneMerc = Setup with { SpyBots = 0, MercBots = 1 };
        var model = new BotLineupModel(lineup, oneMerc, 1, 0);
        Assert.Equal([((byte)0, 1), ((byte)1, 1)], model.Slots);
        Assert.False(model.InSession((0, 1)));
        Assert.True(model.InSession((1, 1)));

        // The second one's settings are kept and are back with it.
        model.Select((1, 1));
        model.Reset();
        Assert.Equal("Two", model.Lineup[1, 2].Name);
        model.Update(oneMerc with { MercBots = 2 }, 1, 0);
        model.Select((1, 2));
        Assert.Equal("Two", model.Bot.Name);
        Assert.True(model.IsChanged);
    }

    [Fact]
    public void A_side_without_bots_has_one_to_prepare()
    {
        var model = new BotLineupModel(BotLineup.Empty.With(new BotProfile(0, 4) { Name = "Four" }), new LobbySetup { Bots = BotFill.Off }, 1, 0);
        Assert.Equal([((byte)0, 1), ((byte)1, 1)], model.Slots);
        Assert.All(model.Slots, s => Assert.False(model.InSession(s)));
        Assert.Equal((0, 0), (model.Count(0), model.Count(1)));
        model.Select((0, 4));
        Assert.Equal(((byte)0, 1), model.Selected);
        model.ResetAll();
        Assert.Empty(model.Lineup.Customized);
    }

    [Fact]
    public void People_joining_and_team_sizes_change_the_open_list()
    {
        LobbySetup fill = new() { Bots = BotFill.Fill, MaxPlayers = 6 };
        var model = new BotLineupModel(BotLineup.Empty, fill, 1, 0);
        Assert.Equal((2, 3), (model.Count(0), model.Count(1)));
        int changes = 0;
        model.Changed += () => changes++;
        model.Select((1, 3));
        model.Update(fill, 1, 1);
        Assert.Equal((2, 2), (model.Count(0), model.Count(1)));
        Assert.Equal(((byte)1, 2), model.Selected);
        Assert.Equal(2, changes);
        model.Update(fill, 1, 1);
        Assert.Equal(2, changes);
        model.Update(fill with { MaxPlayers = 8 }, 1, 1);
        Assert.Equal((3, 3), (model.Count(0), model.Count(1)));
        Assert.Equal((0, 1), BotLineupModel.HostAlone(fill with { Mode = EGameMode.GM_MercDeathMatch }));
        Assert.Equal((1, 0), BotLineupModel.HostAlone(fill));
    }

    [Fact]
    public void A_profile_applies_to_any_bot_of_its_side_and_says_what_the_session_leaves_out()
    {
        var profile = new SavedBotProfile("Rifleman", new BotProfile(1, 1) { Name = "Slate", Skill = AiSkill.Hard, Weapon = "Svm.AK47", GadgetText = "SBase.SGadFragGrenade" });
        LobbySetup original = Setup with { Alternate = (AlternateRules.Default with { On = true }).WithGadget(1, GadgetIndex("SBase.SGadFragGrenade"), false) };
        var model = new BotLineupModel(BotLineup.Empty, original, 1, 0);
        model.Apply(profile);
        Assert.True(model.Bot.IsDefault); // The spy that is selected first takes no mercenary's profile.
        model.Select((1, 3));
        model.Apply(profile);
        Assert.Equal(profile.For(3), model.Bot);
        Assert.Equal(MercPrimarySelection.Rifle, model.Gear(model.Bot).ChosenWeapon);
        Assert.Empty(model.Bot.Weapon); // The AK-47 left the game: the usual gun.
        Assert.Single(model.Replaced(model.Bot));
        model.Update(Setup, 1, 0);
        Assert.Empty(model.Replaced(model.Bot));
    }

    [Fact]
    public void A_bot_keeps_a_gun_that_is_off_and_random_bots_do_not_get_one()
    {
        LobbySetup setup = Setup with { Alternate = (AlternateRules.Default with { On = true }).WithMercWeapon(0, false).WithMercWeapon(2, false) };
        var model = new BotLineupModel(BotLineup.Empty.With(new BotProfile(1, 1) { Weapon = MercPrimarySelection.Shotgun }), setup, 1, 0);
        model.Select((1, 1));
        Assert.Equal(MercPrimarySelection.Uzi, model.Gear(model.Bot).ChosenWeapon);
        Assert.Contains("is off in this session", Assert.Single(model.Replaced(model.Bot)));
        Assert.Equal(MercPrimarySelection.Shotgun, model.Bot.Weapon);
        for (int seed = 0; seed < 20; seed++)
        {
            model.RandomizeAll(new Random(seed));
            Assert.All(model.Slots.Where(s => s.Team == 1), s => Assert.Equal(MercPrimarySelection.Uzi, model.Lineup[s.Team, s.Number].Weapon));
        }
    }

    private static int GadgetIndex(string path) =>
        new OpenScct.Game.SBase.STeamDefenseur().ClassInventory.Select(c => c.Path).ToList().FindIndex(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Gadgets_start_from_the_usual_kit_and_swap()
    {
        var model = new BotLineupModel(BotLineup.Empty, Setup, 0, 0);
        model.Select((1, 1));
        string[] usual = Loadouts.BotKit(spy: false).Select(c => c.Path!).ToArray();
        Assert.Equal(usual, model.Gear(model.Bot).Gadgets);
        model.ChooseGadget(0, usual[1]);
        Assert.Equal([usual[1], usual[0], usual[2], usual[3]], model.Bot.Gadgets);
        model.ChooseGadget(3, "SBase.SGadFlareLauncher");
        Assert.Equal("SBase.SGadFlareLauncher", model.Bot.Gadgets[3]);
        model.UseVariedGadgets();
        Assert.True(model.Bot.IsDefault);
        Assert.Equal([MercPrimarySelection.Rifle, MercPrimarySelection.Uzi, MercPrimarySelection.Shotgun], model.Gear(model.Bot).Weapons);
        model.ChooseWeapon("Svm.AK47");
        Assert.Equal(MercPrimarySelection.Rifle, model.Gear(model.Bot).ChosenWeapon);
        Assert.Contains(CosmeticSlot.GunAr, model.LookSlots); // What he carries here: the original rifle.

        model.ChooseWeapon(MercPrimarySelection.Shotgun);
        Assert.Contains(CosmeticSlot.GunShotgun, model.LookSlots);
    }

    [Fact]
    public void Random_bots_obey_the_session_and_have_their_own_names()
    {
        LobbySetup strict = Setup with
        {
            Alternate = (AlternateRules.Default with { On = true, SpyGadgetCount = 2 }).WithGadget(0, 0, false),
        };
        var model = new BotLineupModel(BotLineup.Empty, strict, 0, 0);
        for (int seed = 0; seed < 40; seed++)
        {
            model.RandomizeAll(new Random(seed));
            BotProfile[] bots = model.Slots.Select(s => model.Lineup[s.Team, s.Number]).ToArray();
            Assert.Equal(bots.Length, bots.Select(b => b.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(bots, b => Assert.Equal(b, b.Checked()));
            Assert.All(bots, b => Assert.NotNull(b.Style));
            Assert.All(bots, b => Assert.False(b.Look.IsDefault));
            Assert.All(bots.Where(b => b.Team == 0), b => Assert.True(b.Gadgets.Count == 2 && !b.Gadgets.Contains("SBase.SGadSmokeGrenade") && b.Weapon == ""));
            Assert.All(bots.Where(b => b.Team == 1), b => Assert.Null(RetiredGuns.Find(b.Weapon)));
        }

        model.ResetAll();
        Assert.False(model.IsChanged);
    }

    [Fact]
    public void Randomizing_keeps_the_hosts_skill()
    {
        var model = new BotLineupModel(BotLineup.Empty, Setup, 0, 0);
        model.Set(model.Bot with { Skill = AiSkill.Expert });
        model.Randomize(new Random(1));
        Assert.Equal(AiSkill.Expert, model.Bot.Skill);
        Assert.Single(model.Lineup.Customized);
    }

    [Fact]
    public void Sliders_start_at_the_skill_and_the_style_and_a_new_one_fills_them_again()
    {
        var model = new BotLineupModel(BotLineup.Empty, Setup with { BotSkill = AiSkill.Hard }, 1, 0);
        model.Select((1, 1));
        Assert.Equal((75, 50), (model.TraitOf(model.Bot, AiTrait.Aim), model.TraitOf(model.Bot, AiTrait.Aggression)));
        model.ChooseStyle(AiStyle.Aggressive);
        Assert.InRange(model.TraitOf(model.Bot, AiTrait.Aggression), 60, 100);

        model.SetTrait(AiTrait.Aim, 10);
        model.SetTrait(AiTrait.Aggression, 0);
        model.SetTrait(AiTrait.Traps, 100);
        Assert.Equal((10, 0, 100), (model.TraitOf(model.Bot, AiTrait.Aim), model.TraitOf(model.Bot, AiTrait.Aggression), model.TraitOf(model.Bot, AiTrait.Traps)));
        Assert.Contains("own traits", BotEditModel.Describe(model.Bot));
        Assert.Equal(model.Lineup, BotLineup.FromText(model.Lineup.ToText()));

        model.ChooseSkill(AiSkill.Expert);
        Assert.Equal((100, 0, 100), (model.TraitOf(model.Bot, AiTrait.Aim), model.TraitOf(model.Bot, AiTrait.Aggression), model.TraitOf(model.Bot, AiTrait.Traps)));
        model.ChooseStyle(AiStyle.Patient);
        Assert.InRange(model.TraitOf(model.Bot, AiTrait.Aggression), 5, 40);
        model.ResetTraits();
        Assert.True(model.Bot.Traits.IsEmpty);
        Assert.Equal((AiSkill.Expert, AiStyle.Patient), (model.Bot.Skill, model.Bot.Style));
    }

    [Fact]
    public void Every_trait_has_a_slider_and_one_plain_line()
    {
        Assert.Equal(Enum.GetValues<AiTrait>().Order(), BotTraitRow.All.Select(r => r.Trait).Order());
        for (int team = 0; team < 2; team++)
            foreach (BotTraitRow row in BotTraitRow.All)
            {
                Assert.Equal(AiTraits.Applies(row.Trait, team), row.Note(team).Length > 0);
                Assert.InRange(row.Note(team).Length, 0, 75);
            }
    }
}
