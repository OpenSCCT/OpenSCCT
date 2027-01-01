using System;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>A joined client and a Disk Hunt disk that is no longer where the map put it.</summary>
public sealed class DiskPickupReplicationTests
{
    private const string Map = "DiskPickup";

    private static readonly FVector Home = new(2000, 0, 3);

    private static readonly FVector Dropped = new(60, 0, 3);

    private static MapCatalog OneDisk()
    {
        var maps = new MapCatalog();
        maps.Register(Map, (world, client) =>
        {
            Level level = world.Level;
            level.BeginLoad();
            SDisk disk = level.SpawnActor(new SDisk { bAlwaysRelevant = true, bActive = true }, Home, default)!;
            Actor?[] actors = [disk];
            if (client) NetMapBinding.PrepareClientMap(level, actors);
            level.EndLoad();
            return new MapInfo(Map, Map, 0, Map, [], [new MapStart(default, default, 0)], actors);
        });
        return maps;
    }

    private sealed class Scene : IDisposable
    {
        public WalkerRig Rig { get; }
        public SDisk Disk { get; }
        public SDisk Copy { get; }
        public SPickupInteraction Entry { get; }
        public SPlayerController Server { get; }
        public SPlayerController Owner { get; }

        public Scene(string link)
        {
            MapCatalog maps = OneDisk();
            Rig = WalkerRig.Create(SimLinkProfile.Get(link), 913, 1,
                new ServerSettings { Maps = maps, Map = Map, SpawnWalkers = false }, new ClientSettings { Maps = maps, Gameplay = true });
            Level level = Rig.Server.World.Level;
            NetCombatBridge.Install(level, Rig.Server.Driver);
            SPlayerController? authority = null;
            Rig.Server.PlayerJoined += slot =>
            {
                var pc = level.Spawn<SPlayerController>()!;
                pc.bIsPlayer = true; pc.Player = new SimNetConnection(); pc.RemoteRole = ENetRole.ROLE_AutonomousProxy;
                slot.Connection.Actor = pc;
                var pawn = level.Spawn<SPawnAttaque>()!; pc.Possess(pawn); pawn.Physics = EPhysics.PHYS_None;
                InteractionMenuRules.EnsureManager(pc); authority = pc;
            };
            Step(600);
            Server = authority!;
            Owner = Assert.IsType<SPlayerController>(Rig.Clients[0].LocalPlayer);
            Disk = level.Actors.OfType<SDisk>().Single();
            Disk.Reset();
            Step(60);

            // Dropped far from home, as a dead carrier leaves it.
            Disk.SetCollision(false, false, false);
            Disk.eventThrow(null, FVector.Zero);
            Disk.SetLocation(Dropped);
            Disk.PickupInteraction!.SetLocation(Dropped);
            Disk.PickupInteraction.SetBase(Disk);
            Disk.SetPhysics(EPhysics.PHYS_None);
            Disk.eventStoppedMoving();
            FVector stand = new(0, 0, 40);
            Server.SBPawn!.Location = stand;
            Server.SBPawn.Physics = EPhysics.PHYS_None;
            Server.GotoState("s_PlayerWalkingSt0H");
            Server.SBPawn.BeginTouch(Disk.PickupInteraction);
            Step(120);
            Entry = Assert.IsType<SPickupInteraction>(Rig.Clients[0].Driver.FindActorByNetGuid((uint)Disk.PickupInteraction.ActorId));
            Copy = Assert.IsType<SDisk>(Entry.Owner);
            Owner.SBPawn!.Location = stand;
            Owner.SBPawn.Physics = EPhysics.PHYS_None;
            Owner.GotoState("s_PlayerWalkingSt0H");
        }

        public void Step(int count) { for (int i = 0; i < count; i++) Rig.Step(); }

        /// <summary>Use pressed and released over the disk, then the server's answer: the walk to it.</summary>
        public void Use()
        {
            Owner.bUsing = 1; Owner.bCanCheckUsingButton = true;
            Assert.True(InteractionMenuRules.DoInteraction(Owner, true));
            Assert.True(Owner.IManager!.IndexOf(Entry) >= 0);
            Owner.IManager.SelectedInteractions = Owner.IManager.IndexOf(Entry);
            Owner.bUsing = 0;
            Assert.Equal(EMenuRelease.InteractionInitSent, InteractionMenuRules.MenuRelease(Owner));
            for (int i = 0; i < 90 && !Owner.IsInState("s_Pickup_GoTo"); i++) Step(1);
            Assert.True(Owner.IsInState("s_Pickup_GoTo"), $"owner in {Owner.GetStateName()}");
        }

        public void Dispose() => Rig.Dispose();
    }

    [Theory]
    [InlineData("100")]
    [InlineData("300")]
    public void The_spy_walks_to_where_the_disk_lies_and_takes_it(string link)
    {
        using var s = new Scene(link);
        Assert.Equal(Dropped.X, s.Copy.Location.X, 1f);
        Assert.Equal(s.Copy.Location, s.Entry.Location);
        s.Use();
        Assert.InRange(s.Owner.SBPawn!.vVandammePos.X, -10f, Dropped.X);
        s.Owner.eventTopSynchro();
        s.Step(90);
        Assert.Contains(s.Disk, s.Server.SBPawn!.Disks);
    }

    [Fact]
    public void A_walk_that_never_arrives_ends_by_itself()
    {
        using var s = new Scene("100");
        s.Use();
        for (int i = 0; i < 10 * 60 && !Walking(s.Owner); i++) s.Step(1);
        Assert.True(Walking(s.Owner), $"owner in {s.Owner.GetStateName()}");
        Assert.NotEqual(EPhysics.PHYS_Repositionnal, s.Owner.SBPawn!.Physics);
    }

    [Fact]
    public void Moving_away_cancels_the_walk()
    {
        using var s = new Scene("100");
        s.Use();
        s.Step(2);
        Assert.True(s.Owner.IsInState("s_Pickup_GoTo"));
        for (int i = 0; i < 6 && !Walking(s.Owner); i++)
        {
            s.Owner.BT_Up = 1; // the forward key
            s.Step(1);
        }

        Assert.True(Walking(s.Owner), $"owner in {s.Owner.GetStateName()}");
        Assert.NotEqual(EPhysics.PHYS_Repositionnal, s.Owner.SBPawn!.Physics);
        s.Step(60);
        Assert.Empty(s.Server.SBPawn!.Disks);
        Assert.True(Walking(s.Server), $"server in {s.Server.GetStateName()}");
    }

    [Fact]
    public void Someone_else_taking_the_disk_ends_the_walk()
    {
        using var s = new Scene("100");
        s.Use();
        s.Disk.PickupInteraction!.bCanPickup = false;
        for (int i = 0; i < 60 && !Walking(s.Owner); i++) s.Step(1);
        Assert.True(Walking(s.Owner), $"owner in {s.Owner.GetStateName()}");
    }

    [Fact]
    public void A_pickup_the_server_refuses_does_not_hold_the_spy()
    {
        using var s = new Scene("100");
        s.Use();
        // Taken by another spy in the same moment: the client cannot know yet.
        s.Disk.SetOwner(s.Rig.Server.World.Level.Spawn<SPlayerController>()!);
        s.Owner.eventTopSynchro();
        for (int i = 0; i < 8 * 60 && !Walking(s.Owner); i++) s.Step(1);
        Assert.Empty(s.Server.SBPawn!.Disks);
        Assert.True(Walking(s.Owner), $"owner in {s.Owner.GetStateName()}");
    }

    /// <summary>Every client hung the disk where it was when it came to rest: a disk with a moving base sent its place no more.</summary>
    [Fact]
    public void A_disk_that_rests_on_something_that_moves_lies_in_the_same_place_for_the_client()
    {
        using var s = new Scene("100");
        // Any actor that is neither the world nor a pawn.
        Actor crate = s.Rig.Server.World.Level.Spawn<SPlayerController>()!;
        Assert.NotNull(crate);
        FVector there = new(90, 40, 20);
        s.Disk.SetLocation(there);
        s.Disk.SetBase(crate);
        s.Step(120);
        Assert.Same(crate, s.Disk.Base);
        Assert.InRange((s.Copy.Location - there).Size(), 0f, 2f);
        s.Disk.Reset();
        s.Step(120);
        Assert.InRange((s.Copy.Location - Home).Size(), 0f, 2f);
    }

    private static bool Walking(SPlayerController pc) => pc.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal);
}
