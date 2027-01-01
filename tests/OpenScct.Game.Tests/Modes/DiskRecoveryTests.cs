using OpenScct.Content.Collision;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Physics;
using OpenScct.Physics.Collision;
using OpenScct.Server;
using Xunit;
using static OpenScct.Game.Tests.AI.AiTestKit;
using K = OpenScct.Game.Modes.K;

namespace OpenScct.Game.Tests.Modes;

/// <summary>Disk Hunt disks never get lost or stuck (spec/objectives/disk-hunt.md#openscct-differences).</summary>
public sealed class DiskRecoveryTests
{
    private static (ModeWorld M, SPlayerController Spy, SDisk[] Disks, FVector[] Homes) Carrier(int count)
    {
        var m = new ModeWorld(EGameMode.GM_DiskHunt);
        SPlayerController spy = m.Start("?Name=S?Team=0", "?Name=M?Team=1")[0];
        var disks = new SDisk[count];
        for (int i = 0; i < count; i++)
        {
            disks[i] = m.Active()[0];
            spy.SetHandItemFromInteraction(disks[i].PickupInteraction);
            spy.GotoState(new Name("s_Pickup"));
            spy.GotoState(new Name("s_PlayerWalkingSt0H"));
        }

        return (m, spy, disks, disks.Select(d => d.InitialLocation).ToArray());
    }

    private static void AssertTakeable(ModeWorld m, SDisk disk)
    {
        Assert.False(disk.bDeleteMe);
        Assert.Null(disk.Owner);
        Assert.Null(disk.Base);
        Assert.True(disk.bActive);
        Assert.False(disk.bHidden);
        Assert.True(disk.PickupInteraction!.bCanPickup);
        Assert.Equal(disk.Location, disk.PickupInteraction.Location);
        Assert.Contains(disk, m.Active());
    }

    [Fact]
    public void A_carrier_who_falls_out_of_the_world_sends_his_disks_home()
    {
        (ModeWorld m, SPlayerController spy, SDisk[] disks, FVector[] homes) = Carrier(2);
        var pawn = (SBasePawn)spy.Pawn!;
        spy.GotoState(new Name("s_PlayerFalling_OutOfWorld"));
        spy.GotoState(new Name("s_Dead"));
        Assert.Empty(pawn.Disks);
        Assert.Equal(0, spy.PlayerReplicationInfo!.iNbObjectivesTaken);
        Assert.Equal(20, m.DiskHunt.TotalObjectivesLeft);
        for (int i = 0; i < disks.Length; i++)
        {
            Assert.Equal(homes[i], disks[i].Location);
            AssertTakeable(m, disks[i]);
        }
    }

    [Fact]
    public void A_disk_reset_in_flight_has_no_owner_and_can_be_taken_again()
    {
        (ModeWorld m, SPlayerController spy, SDisk[] disks, FVector[] homes) = Carrier(1);
        spy.GotoState(new Name("s_Dead"));
        disks[0].eventReset();
        Assert.Equal(homes[0], disks[0].Location);
        AssertTakeable(m, disks[0]);
    }

    [Fact]
    public void A_carrier_who_disconnects_leaves_his_disks_in_the_round()
    {
        (ModeWorld m, SPlayerController spy, SDisk[] disks, _) = Carrier(3);
        Pawn pawn = spy.Pawn!;
        spy.Destroy();
        pawn.Destroy();
        Assert.Equal(20, m.DiskHunt.TotalObjectivesLeft);
        Assert.All(disks, d => { Assert.False(d.bDeleteMe); Assert.True(d.bActive); Assert.Null(d.Base); });
    }

    [Fact]
    public void A_carrier_who_changes_team_leaves_his_disks_in_the_round()
    {
        (ModeWorld m, SPlayerController spy, SDisk[] disks, _) = Carrier(2);
        Assert.True(m.Game.eventChangeTeam(spy, 1, true));
        Assert.Empty(((SBasePawn)spy.Pawn!).Disks);
        Assert.Equal(20, m.DiskHunt.TotalObjectivesLeft);
        Assert.All(disks, d => { Assert.True(d.bActive); Assert.Null(d.Base); });
    }

    [Fact]
    public void A_pawn_that_goes_with_disks_still_on_it_sends_them_home()
    {
        (ModeWorld m, SPlayerController spy, SDisk[] disks, FVector[] homes) = Carrier(2);
        spy.Pawn!.Destroy();
        Assert.Equal(20, m.DiskHunt.TotalObjectivesLeft);
        for (int i = 0; i < disks.Length; i++)
        {
            Assert.Equal(homes[i], disks[i].Location);
            AssertTakeable(m, disks[i]);
        }
    }

    // ---- with real collision -------------------------------------------------------------------------------------

    private static SDisk Disk(PawnRig rig, FVector at)
    {
        SDisk disk = rig.Level.SpawnActor(new SDisk { bStatic = false, bNoDelete = false }, at, default)!;
        disk.Reset();
        return disk;
    }

    private static void Run(PawnRig rig, float seconds)
    {
        for (int i = 0; i < (int)(seconds * 60f); i++)
        {
            rig.Step(default);
        }
    }

    [Theory]
    [InlineData(-3000f)]
    [InlineData(0f)]
    public void A_disk_thrown_into_a_pit_goes_home_at_once(float deathHeight)
    {
        PawnRig rig = Rig(Floor(300f), null, V(0, 0, 0));
        rig.Level.Info.fDeathPawnHeight = deathHeight;
        FVector home = V(100, 100, 3);
        SDisk disk = Disk(rig, home);
        disk.eventThrow(null, FVector.Zero);
        disk.bCollideWorld = false;
        disk.SetLocation(V(900, 900, 0));
        Run(rig, 8f);
        Assert.False(disk.bDeleteMe);
        Assert.Equal(home, disk.Location);
        Assert.True(disk.PickupInteraction!.bCanPickup);
        Assert.Null(disk.Owner);
        Assert.Equal(EPhysics.PHYS_None, disk.Physics);
    }

    /// <summary>A carrier dies on, beside and between a table, a wall, a corner and a stair, with six disks each time.</summary>
    [Fact]
    public void Disks_dropped_among_furniture_walls_and_stairs_all_come_to_rest_where_they_can_be_taken()
    {
        CollisionDataBuilder level = Floor();
        level.AddBox(V(200, -60, 0), V(320, 60, 45));
        level.AddBox(V(200, -60, 70), V(320, 60, 74));
        level.AddBox(V(-400, 200, 0), V(400, 216, 400));
        level.AddBox(V(384, -400, 0), V(400, 400, 400));
        for (int i = 0; i < 8; i++)
        {
            level.AddBox(V(-300 + 24 * i, -300, 0), V(-300 + 24 * (i + 1), -200, 14 * (i + 1)));
        }

        PawnRig rig = Rig(level, null, V(0, 0, 0));
        FVector home = V(-1000, -1000, 3);
        var wrong = new List<string>();
        foreach ((float x, float y, float z) in new[]
        {
            (168f, 0f, 60f), (200f, 0f, 60f), (260f, 0f, 60f), (319f, 59f, 134f), (0f, 199f, 60f), (0f, 208f, 60f), (383f, 199f, 60f),
            (383f, 60f, 60f), (-300f, -250f, 60f), (-200f, -250f, 60f), (-150f, -200f, 100f), (-109f, -250f, 113f), (0f, 0f, 1f),
        })
        {
            var disks = new SDisk[6];
            for (int i = 0; i < disks.Length; i++)
            {
                disks[i] = Disk(rig, home);
                disks[i].PickupInteraction!.bCanPickup = false;
                disks[i].bCollideWorld = false;
                disks[i].SetCollision(false, false, false);
                disks[i].SetLocation(V(x, y, z));
                disks[i].eventThrow(null, new FVector(30f * i, 30f * i, 30f * i));
            }

            Run(rig, 4f);
            foreach (SDisk disk in disks)
            {
                bool floor = rig.Collision!.LineCheck(out _, disk, disk.Location - new FVector(0f, 0f, disk.CollisionHeight + 4f),
                    disk.Location, new FVector(disk.CollisionRadius, disk.CollisionRadius, 1f), ETraceFlags.TRACE_World);
                if (disk.Physics != EPhysics.PHYS_None || !disk.PickupInteraction!.bCanPickup || disk.Owner is not null ||
                    (!floor && disk.Location != home))
                {
                    wrong.Add($"dropped at ({x},{y},{z}): {disk.Location} {disk.Physics} floor={floor}");
                }

                disk.Destroy();
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    /// <summary>The disks of the maps collide by their mesh. Dropped together they must not come to rest on one another.</summary>
    [Fact]
    public void Disks_with_a_mesh_dropped_from_one_point_all_reach_the_floor()
    {
        CollisionDataBuilder level = Floor();
        for (int i = 0; i < 6; i++)
        {
            level.AddBoxMeshCollider(ColliderKind.Gpo, "Disk" + i, CollisionDataBuilder.WorldFlags, [(V(-3, -3, -3), V(3, 3, 3))], V(0, 0, 60));
        }

        PawnRig rig = Rig(level, null, V(-900, -900, 0));
        FVector home = V(-1000, 1000, 3);
        SDisk[] disks = [.. Enumerable.Range(0, 6).Select(_ => Disk(rig, home))];
        rig.Collision!.BindLevel(rig.Level, id => disks[int.Parse(id[4..])]);
        foreach (SDisk disk in disks)
        {
            disk.bCollideWorld = false;
            disk.SetLocation(V(0, 0, 60));
        }

        for (int i = 0; i < disks.Length; i++) disks[i].eventThrow(null, new FVector(30f * i, 30f * i, 30f * i));
        Run(rig, 4f);
        Assert.All(disks, d =>
        {
            Assert.Equal(EPhysics.PHYS_None, d.Physics);
            Assert.InRange(d.Location.Z, 2f, 4f);
            Assert.False(d.Base is SDisk);
        });
    }

    [Fact]
    public void A_disk_lying_on_something_that_moves_leaves_it_when_it_goes_home()
    {
        PawnRig rig = Rig(Floor(), null, V(0, 0, 0));
        FVector home = V(500, 500, 3);
        SDisk disk = Disk(rig, home), other = Disk(rig, V(200, 0, 3));
        disk.SetLocation(V(200, 0, 9));
        disk.SetBase(other);
        disk.Reset();
        Assert.Equal(home, disk.Location);
        Assert.Null(disk.Base);
    }

    [Theory]
    [InlineData(-1f, false)]
    [InlineData(-2.4f, true)]
    [InlineData(-9f, true)]
    [InlineData(4f, false)]
    public void Only_a_home_sunk_by_its_own_height_is_lifted_onto_the_floor(float height, bool lifted)
    {
        PawnRig rig = Rig(Floor(), null, V(0, 0, 0));
        FVector at = V(300, 300, height);
        SDisk disk = rig.Level.SpawnActor(new SDisk { bStatic = false, bNoDelete = false, bCollideWorld = false }, at, default)!;
        disk.LiftOntoFloor();
        FVector expected = lifted ? V(300, 300, K.SunkDiskClearance + 0.5f) : at;
        Assert.Equal(expected.Z, disk.Location.Z, 0.2f);
        Assert.Equal(disk.Location, disk.InitialLocation);
        Assert.Equal(disk.Location, disk.PickupInteraction!.Location);
        disk.Reset();
        Assert.Equal(expected.Z, disk.Location.Z, 0.2f);
    }

    [Fact]
    public void A_disk_on_the_floor_under_a_low_shelf_stays_there()
    {
        CollisionDataBuilder level = Floor();
        level.AddBox(V(250, 250, 16), V(350, 350, 18));
        PawnRig rig = Rig(level, null, V(0, 0, 0));
        SDisk disk = rig.Level.SpawnActor(new SDisk { bStatic = false, bNoDelete = false, bCollideWorld = false }, V(300, 300, 8), default)!;
        disk.LiftOntoFloor();
        Assert.Equal(V(300, 300, 8), disk.Location);
    }

    /// <summary>Local only: the shipped maps of SVM_CONTENT, on the server and on a client alike.</summary>
    [Theory]
    [InlineData("SancD", "SDisk3482")]
    [InlineData("SancE", "SDisk535")]
    [InlineData("ScheU", "SDisk54285", "SDisk54301")]
    [InlineData("StroD", "SDisk22620")]
    [InlineData("SteeE")]
    [InlineData("SCDA_BOSG2")]
    [InlineData("SCDA_REDG6")]
    public void The_sunk_disks_of_the_shipped_maps_are_lifted(string map, params string[] expected)
    {
        Assert.SkipUnless(AI.BotScene.Has(map), $"The map {map} is not in this checkout (SVM_CONTENT names converted maps).");
        Assert.Equal(expected, Lifted(map, false));
        Assert.Equal(expected, Lifted(map, true));
    }

    private static string[] Lifted(string map, bool client)
    {
        var world = new World(1, client ? ENetMode.NM_Client : ENetMode.NM_DedicatedServer);
        Assert.True(AI.BotScene.Maps.TryLoad(world, map, client, out MapInfo? info, out string? error), error);
        var lifted = new List<string>();
        foreach (OpenScct.Content.ActorRecord record in info!.Loaded!.Gameplay.Actors)
        {
            if (info.Loaded.ActorOf(record) is SDisk disk)
            {
                FVector authored = record.Location;
                if (disk.Location != authored) lifted.Add(record.Id);
            }
        }

        lifted.Sort(System.StringComparer.Ordinal);
        return lifted.ToArray();
    }
}
