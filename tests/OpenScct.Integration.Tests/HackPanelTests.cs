using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;
using OpenScct.Game.Svm;
using OpenScct.Net;
using OpenScctGame.Play.Session;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>Svm.HackPanel (spec/svmap/1.2/hack-panels.md), used with the ordinary key over a delayed link.</summary>
public sealed class HackPanelTests
{
    private static HackPanel Spawn(PlacedPlayer run, FVector at, string door)
    {
        HackPanel panel = run.Server.XLevel!.SpawnActor(new HackPanel
        {
            bStatic = false, bNoDelete = false, bAlwaysRelevant = true, RemoteRole = ENetRole.ROLE_SimulatedProxy,
            bCollideActors = false, iHackingTime = 1, fInteractionRadius = 60, fInteractionHeight = 90,
            UseRelativeLocation = new FVector(47, 0, 0), InteractionClass = new ClassRef("SBase.STriggerInteraction"),
            Event = new Name(door),
        }, at, new FRotator(0, 32768, 0))!;
        Assert.IsType<STriggerInteraction>(panel.InteractionObj).bAlwaysRelevant = true;
        return panel;
    }

    private static void Use(PlacedPlayer run, Func<bool> done)
    {
        run.Session.Input.Set("bUsing", true);
        run.Ticks(12);
        run.Session.Input.Set("bUsing", false);
        for (int i = 0; i < 12 * Sim.Hz && !done(); i++) run.Tick();
    }

    private sealed class Door : Actor
    {
        public int Opened;

        protected override void Trigger(Actor? Other, Pawn? EventInstigator) => Opened++;
    }

    [Theory]
    [InlineData("nothing")]
    [InlineData("moves")]
    [InlineData("hit")]
    [InlineData("dies")]
    public void AFinishedHackCountsOnceWhateverHappensBeforeTheOwnerAnswers(string what)
    {
        using var run = new PlacedPlayer("TestBox", PlaySide.Spy, new SimLinkProfile("300", 300, 0, 0f));
        run.Place(run.Server.Location, 0);
        SPlayerController server = run.Session.ServerController!;
        HackPanel panel = Spawn(run, run.Server.Location + new FVector(50, 0, 0), "Door_A");
        Door door = server.XLevel.SpawnActor(new Door { Tag = new Name("Door_A") }, FVector.Zero, default)!;
        run.Ticks(180);
        Use(run, () => server.IsInState("s_Hack_Use"));
        for (int i = 0; i < 5 * Sim.Hz && server.IsInState("s_Hack_Use"); i++) run.Tick();
        Assert.True(server.IsInState("s_Hack_Leave"), server.GetStateName().ToString());
        Assert.True(run.ClientController.IsInState("s_Hack_Use"));

        if (what == "moves") run.Session.Input.Set("BT_Up", true);
        if (what == "hit") server.PawnTakeDamage(10, null, run.Server.Location, default, SDamageType.SDTBase, 2, 0);
        if (what == "dies") server.PawnTakeDamage(1000, null, run.Server.Location, default, SDamageType.SDTBase, 2, 0);
        run.Ticks(120);
        Assert.Equal(1, door.Opened);
        Assert.True(panel.Hacked);
        Assert.False(panel.InteractionObj!.bInUse);
        Assert.False(run.ClientController.IsInState("s_Hack_Use"));
    }

    [Theory]
    [InlineData(PlaySide.Spy)]
    [InlineData(PlaySide.Merc)]
    public void A_spy_hacks_every_panel_of_a_door_and_a_mercenary_repairs_them(PlaySide side)
    {
        bool spy = side == PlaySide.Spy;
        using var run = new PlacedPlayer("TestBox", side, SimLinkProfile.B);
        run.Place(run.Server.Location, 0);
        FVector at = run.Server.Location + new FVector(50, 0, 0);
        HackPanel panel = Spawn(run, at, "Door_A"), twin = Spawn(run, at + new FVector(2000, 0, 0), "Door_A"),
            other = Spawn(run, at + new FVector(4000, 0, 0), "Door_B");
        run.Ticks(180);
        Assert.False(panel.Hacked);
        Assert.Equal(Usable.U_SPAWNOFFENSE, ((STriggerInteraction)panel.InteractionObj!).UsableBy);

        // The wrong side can do nothing at it.
        if (!spy)
        {
            Use(run, () => panel.Hacked);
            Assert.False(panel.Hacked);
            panel.Used(null);
            run.Ticks(60);
        }

        Assert.Equal(!spy, panel.Hacked);
        Use(run, () => panel.Hacked == spy);
        Assert.Equal(spy, panel.Hacked);
        Assert.Equal(spy, twin.Hacked);
        Assert.Equal(spy, twin.IsPresenceActive);
        Assert.False(other.Hacked);
        run.Ticks(60);
        Assert.Equal(spy ? Usable.U_SPAWNDEFENSE : Usable.U_SPAWNOFFENSE, ((STriggerInteraction)twin.InteractionObj!).UsableBy);
    }
}
