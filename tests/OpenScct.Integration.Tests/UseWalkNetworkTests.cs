using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using OpenScctGame.Play.Session;
using Xunit;
using K = OpenScct.Game.Objectives.K;

namespace OpenScct.Integration.Tests;

/// <summary>The walk to a panel starts when Use is released, and the server's answer only confirms or refuses it.</summary>
public sealed class UseWalkNetworkTests
{
    private const int RoundTripTicks = 12;
    private static readonly SimLinkProfile Distant = new("200", 200, 20, 0f);

    private static SInterrupteur SpawnPanel(Actor user, bool hold = false, float distance = 90f, float radius = 100f)
    {
        SInterrupteur panel = user.XLevel!.SpawnActor(new SInterrupteur
        {
            bStatic = false, bNoDelete = false, bAlwaysRelevant = true, RemoteRole = ENetRole.ROLE_SimulatedProxy,
            bCollideActors = false, iHackingTime = hold ? 0 : 3, bMaintainsSwitch = hold,
            fInteractionRadius = radius, fInteractionHeight = 100,
            UseRelativeLocation = new FVector(60, 0, 0), InteractionClass = new ClassRef("SBase.STriggerInteraction"),
        }, user.Location + new FVector(distance, 0, 0), new FRotator(0, 32768, 0))!;
        STriggerInteraction entry = Entry(panel);
        entry.bAlwaysRelevant = entry.bUsable = true;
        entry.UsableBy = Usable.U_BOTH;
        return panel;
    }

    private static STriggerInteraction Entry(SInterrupteur panel) => (STriggerInteraction)panel.InteractionObj!;

    private static PlacedPlayer SpyAtPanel(SimLinkProfile? link, out SInterrupteur panel, bool hold = false)
    {
        var run = new PlacedPlayer("TestBox", PlaySide.Spy, link);
        run.Place(run.Server.Location, 0);
        panel = SpawnPanel(run.Server, hold);
        run.Ticks(180);
        return run;
    }

    private static void ReleaseUse(PlacedPlayer run)
    {
        run.Session.Input.Set("bUsing", true);
        run.Ticks(12);
        Assert.True(run.ClientController.IsInState(K.s_MenuInteraction));
        run.Session.Input.Set("bUsing", false);
        run.Ticks(2);
    }

    private static int TicksUntil(PlacedPlayer run, Func<bool> done)
    {
        int ticks = 0;
        while (!done() && ticks < 12 * Sim.Hz)
        {
            run.Tick();
            ticks++;
        }

        Assert.True(done());
        return ticks;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheWalkStartsAtOnceAndRunsOnce(bool hold)
    {
        using PlacedPlayer run = SpyAtPanel(Distant, out SInterrupteur panel, hold);
        SPlayerController owner = run.ClientController;
        float start = run.Client.Location.X;
        ReleaseUse(run);
        Assert.True(owner.IsInState(hold ? K.s_Maintain_GoTo : K.s_Hack_GoTo), owner.GetStateName().ToString());

        bool entered = false;
        TicksUntil(run, () =>
        {
            entered |= owner.IsInState(hold ? K.s_Maintain_Enter : K.s_Hack_Enter);
            Assert.False(entered && owner.IsInState(hold ? K.s_Maintain_GoTo : K.s_Hack_GoTo), "the order started the walk again");
            return Entry(panel).IsInState(hold ? K.s_Maintain_Use : K.s_Hacking);
        });
        Assert.NotEqual(start, run.Client.Location.X);
        Assert.InRange((run.Client.Location - run.Server.Location).Size(), 0f, 2f);
    }

    [Fact]
    public void TheWholeHackTakesAsLongAsWithoutPing()
    {
        int near = HackTicks(null), far = HackTicks(Distant);
        Assert.InRange(far, near, near + RoundTripTicks);

        static int HackTicks(SimLinkProfile? link)
        {
            using PlacedPlayer run = SpyAtPanel(link, out SInterrupteur panel);
            ReleaseUse(run);
            int ticks = TicksUntil(run, () => Entry(panel).IsInState(K.s_Hacking));
            return ticks + TicksUntil(run, () => !Entry(panel).IsInState(K.s_Hacking));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARefusedWalkGivesControlBack(bool armed)
    {
        using PlacedPlayer run = SpyAtPanel(Distant, out SInterrupteur panel);
        if (armed)
        {
            run.Tap("bFireMode");
            TicksUntil(run, () => run.Client.WeaponLoaded != 0 && run.ClientController.IsInState("s_PlayerWalkingSt2H"));
        }

        ReleaseUse(run);
        Entry(panel).bUsable = false;
        run.Session.Input.Set("BT_Left", true);
        float walkedTo = 0f;
        TicksUntil(run, () =>
        {
            walkedTo = run.Client.Location.Y;
            return run.ClientController.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal);
        });
        run.Ticks(Sim.Hz);
        Assert.True(MathF.Abs(run.Client.Location.Y - walkedTo) > 50f, "the held key does not move the player");
        Assert.Equal(armed, run.Client.WeaponLoaded != 0);
        Assert.Equal(run.Server.WeaponLoaded, run.Client.WeaponLoaded);
        run.Session.Input.Set("BT_Left", false);
        run.Ticks(Sim.Hz);
        Assert.False(Entry(panel).IsInState(K.s_Hacking));
        Assert.Equal(run.ClientController.GetStateName(), run.Session.ServerController!.GetStateName());
        Assert.InRange((run.Client.Location - run.Server.Location).Size(), 0f, 2f);
    }

    [Fact]
    public void AHitDuringTheRoundTripEndsTheWalk()
    {
        using PlacedPlayer run = SpyAtPanel(Distant, out SInterrupteur panel);
        SPlayerController server = run.Session.ServerController!;
        server.fSpawnProtectionEnd = 0f;
        ReleaseUse(run);
        server.PawnTakeDamage(10, null, run.Server.Location, new FVector(100, 0, 0), SDamageType.SDamage_Charged, 2, 0);
        Assert.False(server.IsInState(K.s_MenuInteraction));
        // The converted get-up clip is longer than the one without content.
        for (int i = 0; i < 10 * Sim.Hz; i++)
        {
            run.Tick();
            Assert.False(Entry(panel).IsInState(K.s_Hacking));
        }

        Assert.StartsWith("s_PlayerWalking", run.ClientController.GetStateName().ToString());
        Assert.Equal(run.ClientController.GetStateName(), server.GetStateName());
    }

    [Fact]
    public void OneOfTwoSpiesAtAPanelGetsIt()
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 617, Distant);
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
            Bots = [new BotSpec("One", BotTeam.Spy, () => new IdleBrain()), new BotSpec("Two", BotTeam.Spy, () => new IdleBrain())],
        }, network.Bind, "server", 0);
        long frame = 0;
        void Tick(int count)
        {
            for (int i = 0; i < count; i++)
            {
                clock.AdvanceTo(VirtualClock.TickToMicroseconds(++frame, Sim.Hz));
                match.Step(clock.NowMicroseconds);
            }
        }

        Tick(900);
        BotClient one = match.Bots[0], two = match.Bots[1];
        SInterrupteur panel = SpawnPanel(match.ServerController(one)!.Pawn!, distance: 200f, radius: 1000f);
        Tick(180);
        foreach (BotClient bot in match.Bots)
        {
            var copy = (STriggerInteraction)bot.Session.Driver.FindActorByNetGuid((uint)Entry(panel).ActorId)!;
            bot.Controller!.eventChangeState(K.s_MenuInteraction);
            Assert.Same(copy, bot.Controller.IManager!.GetCurrentInteraction());
            bot.Controller.InteractionInit(copy, 0);
            Assert.True(bot.Controller.IsInState(K.s_Hack_GoTo), bot.Controller.GetStateName().ToString());
        }

        Tick(4 * Sim.Hz);
        Assert.NotEqual(Uses(one), Uses(two));
        Assert.Equal(Uses(one), match.ServerController(one)!.IsInState(K.s_Hack_Use));
        Assert.Equal(Uses(two), match.ServerController(two)!.IsInState(K.s_Hack_Use));

        static bool Uses(BotClient bot) => bot.Controller!.IsInState(K.s_Hack_Use);
    }

    private sealed class IdleBrain : BotBrain
    {
        public override BotInput Think(BotContext context) => BotInput.Idle;
    }
}
