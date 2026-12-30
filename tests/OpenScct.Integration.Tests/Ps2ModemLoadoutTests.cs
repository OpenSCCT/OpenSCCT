using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Equipment;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.Server.Online;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>The PS2 Sabotage modem through the lobby's options, the login and the loadout calls of a real link.</summary>
public sealed class Ps2ModemLoadoutTests
{
    private sealed class Hands : BotBrain
    {
        public BotInput Input;

        public override BotInput Think(BotContext context) => Input;
    }

    private sealed class ChosenGear : ILoadoutSource
    {
        public ClassRef[] Gadgets(bool Spy) => [new("SBase.SGadStickyCam"), new("SBase.SGadSmokeGrenade"), default, default];

        public ClassRef Weapon(bool Spy) => Loadouts.SpyWeapon;
    }

    [Theory]
    [InlineData("A")]
    [InlineData("200")]
    public void A_spy_has_the_modem_at_every_spawn_and_Use_selects_it_at_a_target(string link)
    {
        var mode = MapCatalog.ModeOfKey("Sabotage")!.Value;
        Assert.True(Loadouts.IsBombMode(mode));
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 92, SimLinkProfile.Get(link));
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
            GameOptions = new LobbySetup { Map = MapCatalog.TestBox, Mode = mode, TimeLimit = 10, SpyLives = 4, MercLives = 3, RespawnSeconds = 3 }.ToOptions(),
            Bots = [new("Spy", BotTeam.Spy, () => new Hands()), new("Merc", BotTeam.Merc, () => new Hands())],
        }, network.Bind, "server", 0);
        Level level = match.Server.World.Level;
        // The box has no Sabotage mission. Without an objective still to do the round ends at the first death.
        SObjective open = level.SpawnActor(new SObjective { bNoDelete = false }, new FVector(0, 0, -20000), default)!;
        var target = level.SpawnActor(new SBombTargetObjectiveTrigger
        {
            bNoDelete = false, bPS2Objective = true, CaptureTime = 30, CollisionRadius = 200, CollisionHeight = 200,
        }, new FVector(0, 0, -20000), default)!;
        BotClient bot = match.Bots[0];
        long frame = 0;
        void Tick(int count)
        {
            for (int i = 0; i < count; i++)
            {
                clock.AdvanceTo(VirtualClock.TickToMicroseconds(++frame, Sim.Hz));
                match.Step(clock.NowMicroseconds);
            }
        }

        SPawnAttaque Body() => Assert.IsAssignableFrom<SPawnAttaque>(match.ServerController(bot)!.Pawn);
        SPawnAttaque Own() => Assert.IsAssignableFrom<SPawnAttaque>(bot.Controller!.Pawn);

        // The kit came over the link: the owner cycles to the modem, and the server follows.
        void Cycle(string when, int gadgets)
        {
            Assert.True(Items(Body()).Count(g => g is SGadBomb) == 1, $"{when}: the server has {string.Join(", ", Items(Body()).Select(g => g.GetType().Name))}");
            Assert.True(Items(Own()).Count(g => g is SGadBomb) == 1, $"{when}: the owner has {string.Join(", ", Items(Own()).Select(g => g.GetType().Name))}");
            Assert.Equal(gadgets, Items(Own()).Count(PawnInventory.IsSelectable));
            Assert.IsNotType<SGadBomb>(Own().SelectedGadget);
            for (int i = 0; i < gadgets && Own().SelectedGadget is not SGadBomb; i++) PawnInventory.NextGadget(Own());
            var modem = Assert.IsType<SGadBomb>(Own().SelectedGadget);
            Assert.True(modem.Ps2ModemProfile);
            Tick(60);
            Assert.Equal(1, Assert.IsType<SGadBomb>(Body().SelectedGadget).Charge);
            PawnInventory.NextGadget(Own());
            Tick(60);
            Assert.IsNotType<SGadBomb>(Body().SelectedGadget);
        }

        for (int i = 0; i < 40 && match.ServerController(bot)?.Pawn is not SPawnAttaque { MyWeapon: not null }; i++) Tick(60);
        Tick(60);

        // A kit chosen in the gear menu right after the spawn.
        bot.Session.World.Level.SetService<ILoadoutSource>(new ChosenGear());
        bot.Controller!.ServerChangeGear();
        Tick(120);
        Assert.Equal(new[] { typeof(SGadStickyCam), typeof(SGadSmokeGrenade), typeof(SGadBomb) }, Items(Body()).Where(PawnInventory.IsSelectable).Select(g => g.GetType()));
        Cycle("after a gear change", 3);

        open.ObjectiveTaken = false;
        SPawnAttaque first = Body();
        ((SPlayerController)first.Controller!).PawnTakeDamage(1000, null, first.Location, default, SDamageType.SDTBase);
        for (int i = 0; i < 30 && (match.ServerController(bot)!.Pawn is not SPawnAttaque { MyWeapon: not null, Health: > 0 } next || ReferenceEquals(next, first)); i++) Tick(60);
        Tick(120);
        Assert.NotSame(first, Body());
        Cycle("after a respawn", 3);

        // The Use key at the target, with nothing else in reach.
        Assert.False(bot.Controller!.TrySelectPs2Modem());
        target.SetLocation(Body().Location);
        target.bActive = true;
        target.bNetDirty = true;
        Tick(120);
        // On a real map each side reads these from the map file. Only the state (bActive) comes over the link.
        int copies = 0;
        foreach (SBombTargetObjectiveTrigger copy in bot.Session.World.Level.AllActors<SBombTargetObjectiveTrigger>())
        {
            if (!copy.bActive) continue;
            (copy.bPS2Objective, copy.CollisionRadius, copy.CollisionHeight) = (true, 200, 200);
            copy.SetLocation(target.Location);
            copies++;
        }

        Assert.Equal(1, copies);
        Assert.Equal(Ps2ModemStep.Select, bot.Controller.NextModemStep());
        ((Hands)bot.Brain).Input = new BotInput { bUsing = 1 };
        Tick(3);
        Assert.IsType<SGadBomb>(Own().SelectedGadget); // the owner does not wait for the server
        ((Hands)bot.Brain).Input = default;
        Tick(60);
        Assert.IsType<SGadBomb>(Body().SelectedGadget);
    }

    private static System.Collections.Generic.IEnumerable<SGadget> Items(SBasePawn pawn)
    {
        for (SGadget? g = pawn.MyGadget; g is not null; g = g.MyGadget) yield return g;
    }
}
