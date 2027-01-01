using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>What gives a spy away without showing him (docs/AI.md, "Signs"), and disks dropped in a real level.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class MercSignTests
{
    private static int YawErrorTo(AiController bot, FVector at) => NavFollower.YawError(bot.Controller.Rotation.Yaw & 0xFFFF,
        NavFollower.YawTo(bot.Pawn!.Location, at) & 0xFFFF);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_laser_on_his_screen_makes_a_merc_quicker_with_cameras_and_does_not_turn_him(bool laser)
    {
        using BotScene scene = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert));
        Assert.True(scene.Pair(350f, 700f, 1, facing: false));
        SBasePawn merc = scene.Merc.Pawn!, spy = scene.Spy.Pawn!;
        // His back to the spy, the dot on what is in front of him.
        FVector away = (merc.Location - spy.Location).SafeNormal();
        scene.Merc.Controller.SetViewRotation(new FRotator(0, away.Rotation().Yaw & 0xFFFF, 0));
        FVector side = new(-away.Y, away.X, 0f);
        FRotator aim = (merc.Location + side * 70f - spy.Location).Rotation();
        scene.Merc.Held = false;
        int best = int.MaxValue;
        float reaction = scene.Merc.CameraReactionTime(scene.World.Now), quickest = reaction;
        void Hold()
        {
            scene.Spy.Controller.SetViewRotation(aim);
            spy.WeaponLoaded = 2;
            ((SWeaponAttaque)((SPawnAttaque)spy).WeaponDummy!).bLaserOn = laser;
            if (scene.Merc.LasersSeen == 0) return;
            quickest = Math.Min(quickest, scene.Merc.CameraReactionTime(scene.World.Now));
            if (scene.Merc.Memory.Find(spy) is { Visible: false, Source: AiContactSource.Sign }) best = 0;
        }

        Hold();
        scene.Step(3.5f, Hold);
        Assert.Equal(laser, scene.Merc.LasersSeen > 0);
        Assert.Equal(laser, quickest < reaction);
        Assert.NotEqual(0, best);
    }

    [Fact]
    public void A_merc_looks_up_at_dust_from_the_ceiling_and_follows_it()
    {
        // Without EMF: he looks into the place with it, and it draws no dust.
        using BotScene scene = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert), rules: g => g.bAvlb_MERC_EMFVision = false);
        SBasePawn merc = null!;
        SPawnAttaque spy = null!;
        FVector ahead = default, side = default, from = default;
        bool found = false;
        for (int i = 0; i < 40 && !found; i++)
        {
            Assert.True(scene.Pair(350f, 700f, i));
            merc = scene.Merc.Pawn!;
            spy = (SPawnAttaque)scene.Spy.Pawn!;
            from = merc.Location;
            // His back to the spy: only the dust can turn the merc's eyes up. The whole row of puffs in the open.
            ahead = (from - spy.Location).SafeNormal();
            ahead = new FVector(ahead.X, ahead.Y, 0f).SafeNormal();
            side = new FVector(-ahead.Y, ahead.X, 0f);
            found = Open(-80f) && Open(0f) && Open(100f);
        }

        Assert.True(found);
        bool Open(float across) => scene.World.LineOpen(AiSight.Eye(merc), from + ahead * 240f + side * across + new FVector(0f, 0f, 150f));
        scene.Merc.Controller.SetViewRotation(new FRotator(0, ahead.Rotation().Yaw & 0xFFFF, 0));
        float step = 0f;
        int puffs = 0, tracked = 0;
        scene.Merc.Held = false;
        Puff();
        scene.Step(3f, Puff);
        void Puff()
        {
            if (scene.Now < step) return;
            if (puffs > 3 && YawErrorTo(scene.Merc, spy.CeilingDustAt) < 3500 && (short)scene.Merc.Controller.Rotation.Pitch > 1500) tracked++;
            step = scene.Now + 0.35f;
            spy.CeilingDustAt = from + ahead * 240f + side * (-80f + 20f * puffs) + new FVector(0f, 0f, 150f);
            spy.CeilingDustTime = scene.Now;
            puffs++;
        }

        Assert.True(scene.Merc.DustSeen >= 3, $"{scene.Merc.DustSeen} of {puffs} puffs seen");
        Assert.True(tracked >= 2, $"followed {tracked} of {puffs}");
    }

    [Fact]
    public void A_merc_does_not_strike_the_air_at_a_spy_beside_a_wall()
    {
        using BotScene scene = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert) with { MeleeUse = 1f });
        SBasePawn merc = null!, spy = null!;
        bool Blocked() => scene.World.Collision.LineCheck(out FCheckResult hit, merc, spy.Location, merc.Location,
            OpenScct.Game.Combat.K.ElbowBox, ETraceFlags.TRACE_AllColliding) && !ReferenceEquals(hit.Actor, spy);
        bool found = false;
        for (int i = 0; i < 200 && !found; i++)
        {
            if (!scene.Pair(105f, 128f, i)) continue;
            merc = scene.Merc.Pawn!;
            spy = scene.Spy.Pawn!;
            found = Blocked() && (merc.Location - spy.Location).Size() < 128f;
        }

        Assert.True(found, "no place beside a wall");
        int health = spy.Health, blockedStrikes = 0, strikes = scene.MercBrain.CloseStrikes;
        int hurt = health;
        scene.Merc.Held = false;
        scene.Step(3f, () =>
        {
            // The spin needs no clear box: it stays on its cooldown.
            scene.Merc.Controller.fLastBerserkTime = scene.Now;
            if (scene.MercBrain.CloseStrikes > strikes && Blocked()) blockedStrikes++;
            strikes = scene.MercBrain.CloseStrikes;
            hurt = Math.Min(hurt, spy.Health);
        });
        Assert.Equal(0, blockedStrikes);
        Assert.True(hurt < health, $"the spy was never hit: {scene.MercBrain.Status}");
    }

    [Fact]
    public void Disks_dropped_together_all_reach_the_floor_and_go_home()
    {
        using BotScene scene = BotScene.Start();
        SBasePawn spy = scene.Spy.Pawn!;
        Level level = scene.World.Level;
        var disks = new SDisk[8];
        FVector home = spy.Location + new FVector(0f, 0f, 10f);
        Assert.True(scene.Pair(350f, 700f, 1));
        for (int i = 0; i < disks.Length; i++)
        {
            disks[i] = level.SpawnActor(new SDisk { bStatic = false, bNoDelete = false }, home, default)!;
            Assert.NotNull(disks[i]);
            disks[i].PickupInteraction!.bCanPickup = false;
        }

        for (int i = 0; i < disks.Length; i++) disks[i].eventThrow(scene.Spy.Controller, new FVector(30f * i, 30f * i, 30f * i));
        scene.Step(4f);
        foreach (SDisk disk in disks)
        {
            Assert.Equal(EPhysics.PHYS_None, disk.Physics);
            Assert.True(disk.PickupInteraction!.bCanPickup);
            Assert.True(scene.World.Collision.LineCheck(out _, disk, disk.Location - new FVector(0f, 0f, disk.CollisionHeight + 4f), disk.Location,
                default, AiWorld.SightFlags), $"disk in the air at {disk.Location}");
        }

        // A merc's touch on one in flight, and the timer for the rest.
        disks[7].eventThrow(scene.Spy.Controller, new FVector(0f, 0f, 200f));
        scene.Step(0.1f);
        disks[7].eventTouch(scene.Merc.Pawn!);
        scene.Step(1f);
        Assert.Equal(home, disks[7].Location);
        Assert.Equal(home, disks[7].PickupInteraction!.Location);
        Assert.True(disks[7].PickupInteraction!.bCanPickup);
        scene.Step(18f);
        foreach (SDisk disk in disks) Assert.Equal(home, disk.Location);
    }
}
