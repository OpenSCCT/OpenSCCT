using System;
using System.Linq;
using OpenScct.Core;
using OpenScct.Game.AI;
using OpenScct.Net.Cosmetics;
using OpenScct.Server.Online;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

/// <summary>Randomize in the bot editor: what is locked stays, and the traits it draws suit the bot.</summary>
public sealed class BotLocksTests
{
    private static readonly LobbySetup Setup = new() { Bots = BotFill.Custom, SpyBots = 2, MercBots = 3, MaxPlayers = 8 };

    private static BotLineupModel Model(byte team = 1)
    {
        var model = new BotLineupModel(BotLineup.Empty, Setup, 0, 0);
        model.Select((team, 1));
        return model;
    }

    [Fact]
    public void Only_the_skill_starts_locked()
    {
        var locks = new BotLocks();
        Assert.Equal([BotLock.Skill], Enum.GetValues<BotLock>().Where(l => locks[l]));
        Assert.DoesNotContain(Enum.GetValues<AiTrait>(), t => locks[t]);
        Assert.Equal(locks.ToText(), BotLocks.Parse(null).ToText());
    }

    [Fact]
    public void Locks_are_remembered_and_names_of_other_versions_are_left_out()
    {
        var locks = new BotLocks();
        int changes = 0;
        locks.Changed += () => changes++;
        locks.Toggle(BotLock.Name);
        locks.Toggle(AiTrait.Caution);
        locks.Toggle(BotLock.Skill);
        BotLocks again = BotLocks.Parse(locks.ToText() + " Hat Trait.Luck");
        Assert.Equal((true, true, false), (again[BotLock.Name], again[AiTrait.Caution], again[BotLock.Skill]));
        Assert.Equal(locks.ToText(), again.ToText());
        Assert.False(BotLocks.Parse(string.Empty).Any);
        locks.Clear();
        locks.Clear();
        Assert.False(locks.Any);
        Assert.Equal(4, changes);
    }

    [Fact]
    public void The_lock_of_the_traits_is_the_lock_of_each()
    {
        var locks = new BotLocks();
        Assert.False(locks.Traits(0));
        locks.Toggle(AiTrait.Stealth);
        Assert.Null(locks.Traits(0));
        Assert.False(locks.Traits(1)); // A mercenary has no such trait.
        locks.ToggleTraits(0);
        Assert.True(locks.Traits(0) == true && locks.Traits(1) == true);
        locks.Toggle(AiTrait.Aim);
        Assert.Null(locks.Traits(1));
        locks.ToggleTraits(1);
        locks.ToggleTraits(1);
        Assert.False(locks.Traits(0));
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)1)]
    public void Whatever_is_locked_stays_and_the_rest_changes(byte team)
    {
        foreach (BotLock held in Enum.GetValues<BotLock>())
        {
            BotLineupModel model = Model(team);
            model.Locks.Clear();
            model.Randomize(new Random(7));
            BotProfile before = model.Bot;
            model.Locks.Toggle(held);
            bool changed = false;
            for (int seed = 0; seed < 25; seed++)
            {
                model.Randomize(new Random(seed));
                Assert.Equal(Value(before), Value(model.Bot));
                changed |= model.Bot != before;
                Assert.Equal(model.Bot, model.Bot.Checked());
            }

            Assert.True(changed);

            object? Value(BotProfile bot) => held switch
            {
                BotLock.Name => bot.Name,
                BotLock.Skill => bot.Skill,
                BotLock.Style => bot.Style,
                BotLock.Weapon => bot.Weapon,
                BotLock.Gadgets => bot.GadgetText,
                _ => string.Join('+', CosmeticCatalog.SlotsOf(bot.Side).Where(s => BotLocks.Of(s) == held).Select(s => bot.Look[s]?.Id)),
            };
        }
    }

    [Fact]
    public void Everything_locked_leaves_every_bot_as_it_is()
    {
        BotLineupModel model = Model();
        model.RandomizeAll(new Random(3));
        BotLineup before = model.Lineup;
        model.Locks.Clear();
        foreach (BotLock held in Enum.GetValues<BotLock>()) model.Locks.Toggle(held);
        model.Locks.ToggleTraits(1);
        model.RandomizeAll(new Random(4));
        Assert.Equal(before, model.Lineup);
    }

    [Fact]
    public void A_locked_trait_keeps_its_value_or_its_preset()
    {
        BotLineupModel model = Model();
        model.SetTrait(AiTrait.Aggression, 95);
        model.Locks.Toggle(AiTrait.Aggression);
        model.Locks.Toggle(AiTrait.Hunting); // Not set by hand.
        for (int seed = 0; seed < 50; seed++)
        {
            model.Randomize(new Random(seed));
            Assert.Equal((95, (int?)null), (model.Bot.Traits[AiTrait.Aggression], model.Bot.Traits[AiTrait.Hunting]));
            Assert.True(model.TraitOf(model.Bot, AiTrait.Caution) <= 45, "a bold bot became a careful one");
            Assert.NotNull(model.Bot.Traits[AiTrait.Caution]);
        }
    }

    [Fact]
    public void Traits_set_by_hand_survive_when_the_traits_are_locked()
    {
        BotLineupModel model = Model(0);
        model.SetTrait(AiTrait.Stealth, 85);
        model.SetTrait(AiTrait.Aim, 5);
        AiTraits before = model.Bot.Traits;
        model.Locks.ToggleTraits(0);
        model.Randomize(new Random(2));
        Assert.Equal(before, model.Bot.Traits);
        model.RandomizeAll(new Random(2));
        Assert.Equal(before, model.Bot.Traits);
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)1)]
    public void Drawn_traits_lie_round_the_skill_and_the_style_and_do_not_contradict(byte team)
    {
        var random = new Random(11);
        const int draws = 1500;
        foreach (AiStyle style in Enum.GetValues<AiStyle>())
        {
            foreach (AiSkill skill in new[] { AiSkill.Easy, AiSkill.Hard })
            {
                var sums = new double[AiTraits.Count];
                int extremes = 0, values = 0;
                for (int i = 0; i < draws / 10; i++)
                {
                    AiTraits drawn = BotTraitDraw.Draw(AiTraits.None, team, skill, style, static _ => false, random);
                    foreach (AiTrait trait in Enum.GetValues<AiTrait>())
                    {
                        if (!AiTraits.Applies(trait, team))
                        {
                            Assert.Null(drawn[trait]);
                            continue;
                        }

                        int value = Assert.NotNull(drawn[trait]);
                        Assert.InRange(value, 0, 100);
                        sums[(int)trait] += value;
                        values++;
                        if (value is < 10 or > 90 && Math.Abs(value - AiTraits.Preset(trait, team, skill, style)) > 5) extremes++;
                    }

                    Assert.InRange(drawn[AiTrait.Aggression]!.Value + drawn[AiTrait.Caution]!.Value, 60, 140);
                }

                Assert.True(extremes < values / 50, $"{extremes} of {values} are extreme");
                foreach (AiTrait trait in Enum.GetValues<AiTrait>().Where(t => AiTraits.Applies(t, team)))
                {
                    double mean = sums[(int)trait] / (draws / 10), preset = AiTraits.Preset(trait, team, skill, style);
                    Assert.True(Math.Abs(mean - preset) < 14, $"{trait} of {skill} {style}: {mean:0} for {preset}");
                }
            }
        }
    }
}
