using System;
using System.Linq;
using OpenScct.Core;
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
    public void The_list_has_the_sessions_bots_and_every_customized_one()
    {
        Assert.Equal(5, new BotLineupModel(BotLineup.Empty, Setup, 1, 0).Slots.Count);
        Assert.Equal([((byte)0, 1), ((byte)1, 1)], new BotLineupModel(BotLineup.Empty, new LobbySetup(), 0, 0).Slots);
        var model = new BotLineupModel(BotLineup.Empty.With(new BotProfile(0, 4) { Name = "Four" }), Setup, 0, 0);
        Assert.Equal(4, model.Slots.Count(s => s.Team == 0));
        model.Select((0, 4));
        Assert.Equal("Four", BotLineupModel.NameOf(model.Bot));
        Assert.Equal("SpyBot4", BotLineupModel.Describe(model.Bot));
        model.Reset();
        Assert.True(model.Bot.IsDefault);
        Assert.True(model.IsChanged);
    }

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
        model.UseUsualGadgets();
        Assert.True(model.Bot.IsDefault);
        Assert.Equal([MercPrimarySelection.Rifle, MercPrimarySelection.Uzi, MercPrimarySelection.OriginalShotgun], model.Gear(model.Bot).Weapons);
        model.ChooseWeapon("Svm.AK47");
        Assert.Equal(MercPrimarySelection.Rifle, model.Gear(model.Bot).ChosenWeapon);
        Assert.Contains(CosmeticSlot.GunAr, model.LookSlots); // What he carries here: the original rifle.

        model = new BotLineupModel(BotLineup.Empty, Setup.WithExtraWeapons(true), 0, 0);
        model.Select((1, 1));
        model.ChooseWeapon(MercPrimarySelection.Shotgun);
        Assert.Equal([CosmeticSlot.Body, CosmeticSlot.Light], model.LookSlots); // The added shotgun has no finishes.
        model.ChooseWeapon("Svm.AK47");
        Assert.Contains(CosmeticSlot.AK47, model.LookSlots);
    }

    [Fact]
    public void Random_bots_obey_the_session_and_have_their_own_names()
    {
        LobbySetup strict = Setup with
        {
            Rifles = false,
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
            Assert.All(bots, b => Assert.Contains(b.Gadgets, BotLineupModel.IsUsed));
            Assert.All(bots.Where(b => b.Team == 0), b => Assert.True(b.Gadgets.Count == 2 && !b.Gadgets.Contains("SBase.SGadSmokeGrenade") && b.Weapon == ""));
            Assert.All(bots.Where(b => b.Team == 1), b => Assert.False(MercPrimarySelection.RequiresRifleOption(b.Weapon)));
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
}
