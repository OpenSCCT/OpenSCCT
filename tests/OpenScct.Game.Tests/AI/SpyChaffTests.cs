using System;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using OpenScct.Game.Svm;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Chaff against beams: dropped at the feet close to one, fired ahead at one on the way (docs/AI.md).</summary>
[Collection(AiMatchCollection.Name)]
public sealed class SpyChaffTests
{
    private static BotScene Scene(ulong seed = 9)
    {
        BotScene s = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert) with { MercIntel = 0f }, seed: seed, spyGear: new BotGear(true, "", ["SBase.SGadChaffeGrenade"]));
        // The merc is held far from it all.
        Assert.True(s.Merc.Pawn!.SetLocation(s.Merc.Pawn!.Location + new FVector(0f, 0f, 14000f)));
        s.Merc.Pawn!.SetPhysics(EPhysics.PHYS_None);
        // The refire time counts from the start of the match, which is only a moment ago.
        for (SGadget? g = s.Spy.Pawn!.MyGadget; g is not null; g = g.MyGadget) g.LastUsed = -10f;
        s.Spy.Controller.fDateLaunchedLastQuickGadget = -10f;
        return s;
    }

    private static string Log(AiController bot) => string.Join("\n", bot.Events.Since(0).Select(e => $"{e.Time:0.0} {e.Text}"));

    /// <summary>A beam across the way at <paramref name="at"/> (a point on the floor), its emitter at one side.</summary>
    private static SLaserTrigger Beam(BotScene s, FVector at, FVector way, float half = 90f)
    {
        FVector side = new FVector(-way.Y, way.X, 0f).SafeNormal();
        FVector middle = at + new FVector(0f, 0f, 60f);
        // As wide as the way is there: an emitter inside a wall is not seen.
        while (half > 40f && !s.World.LineOpen(AiSight.Eye(s.Spy.Pawn!), middle - side * (half + 8f))) half -= 5f;
        SLaserTrigger laser = s.World.Level.SpawnActor(new SLaserTrigger { bStatic = false, bNoDelete = false, SpawnPerCent = 100 }, middle - side * half, default)!;
        laser.GotoState(new Name("s_Active"));
        laser.LaserEndLocation = middle + side * half;
        laser.Event = new Name("vault");
        SAlarm alarm = s.World.Level.SpawnActor(new SAlarm { bStatic = false, bNoDelete = false }, at + new FVector(0f, 0f, 200f), default)!;
        alarm.Tag = laser.Event;
        alarm.ObjectiveTriggersToLock.Add(null);
        return laser;
    }

    /// <summary>The spy walks until his route has a flat straight of <paramref name="length"/> before him.</summary>
    private static bool Straight(BotScene s, float length, out FVector at, out FVector way)
    {
        FVector found = default, direction = default;
        bool ok = s.Until(() =>
        {
            NavFollower? follower = s.Spy.Brain?.Follower;
            if (follower is null || s.Spy.Pawn is not { Physics: EPhysics.PHYS_Walking } pawn || follower.NextIndex >= follower.Path.Count) return false;
            FVector feet = NavFollower.Feet(pawn);
            for (int i = follower.NextIndex; i < follower.Path.Count; i++)
            {
                FVector to = follower.Path[i].Point - feet;
                float far = NavFollower.Horizontal(to);
                if (far < length) continue;
                if (far > length + 120f || MathF.Abs(to.Z) > 20f || !s.World.LineOpen(feet + new FVector(0f, 0f, 60f), follower.Path[i].Point + new FVector(0f, 0f, 60f))) return false;
                found = follower.Path[i].Point;
                direction = to;
                return true;
            }

            return false;
        }, 20f);
        at = found;
        way = direction;
        return ok;
    }

    [Fact]
    public void ASpyWithoutEnergyDropsAChaffBeforeABeam()
    {
        using BotScene s = Scene();
        s.Release(s.Spy);
        Assert.True(Straight(s, 330f, out FVector at, out FVector way), "no straight way");
        SLaserTrigger laser = Beam(s, at, way);
        var spy = (SPawnAttaque)s.Spy.Pawn!;
        var gone = false;
        s.Until(() =>
        {
            spy.EnergyLevel = 0;
            Assert.False(SpySecurity.Active(laser) && SpySecurity.Covers(laser, spy.Location, spy.CollisionRadius, spy.CollisionHeight), $"walked into it\n{Log(s.Spy)}");
            return gone = !SpySecurity.Active(laser);
        }, 12f);
        Assert.True(gone, $"beam still there, {(spy.Location - at).Size():0} uu off, {s.Spy.Gadgets.Active} {s.Spy.Status}\n{Log(s.Spy)}");
        Assert.Equal(1, s.Spy.Gadgets.ChaffsDropped);
        Assert.Equal(0, s.Spy.Gadgets.ChaffsFired);
    }

    /// <summary>
    /// OrphE's pair at (-1520, 856), 64 uu one over the other and 186 uu beside the way: from 195 uu before them a chaff
    /// reached the lower one only. The upper beam locked the flags for 20 s.
    /// </summary>
    [Fact]
    public void AChaffThatReachesOnlyOneOfAPairIsNotDroppedYet()
    {
        using BotScene s = Scene();
        FVector feet = NavFollower.Feet(s.Spy.Pawn!);
        SLaserTrigger Emitter(float up)
        {
            SLaserTrigger laser = s.World.Level.SpawnActor(new SLaserTrigger { bStatic = false, bNoDelete = false, SpawnPerCent = 100 }, feet + new FVector(195f, 186f, up), default)!;
            laser.GotoState(new Name("s_Active"));
            return laser;
        }

        SLaserTrigger low = Emitter(22f), high = Emitter(86f);
        Assert.True(SpySecurity.LocksAll(feet, low, [low]));
        Assert.False(SpySecurity.LocksAll(feet, low, [low, high]));
        Assert.True(SpySecurity.LocksAll(feet + new FVector(60f, 0f, 0f), low, [low, high]));
        // Locked already: it does not matter any more.
        high.eventSetLockedByChaff(30f);
        Assert.True(SpySecurity.LocksAll(feet, low, [low, high]));
    }

    /// <summary>Two emitters beside each other, as on OrphE: one chaff has to take both, or the other beam still raises the alarm.</summary>
    [Fact]
    public void OneChaffTakesBothEmittersOfAPair()
    {
        int through = 0;
        for (ulong seed = 9; seed < 17; seed++)
        {
            using BotScene s = Scene(seed);
            s.Release(s.Spy);
            if (!Straight(s, 330f, out FVector at, out FVector way)) continue;
            bool known = false;
            SLaserTrigger near = Beam(s, at, way, 186f), far = Beam(s, at + new FVector(0f, 0f, 64f), way, 186f);
            var spy = (SPawnAttaque)s.Spy.Pawn!;
            s.Until(() =>
            {
                spy.EnergyLevel = 0;
                // One round a corner cannot be known in time.
                known |= ((SpyAi)s.Spy.Brain!).Security.Known.Contains(near) && ((SpyAi)s.Spy.Brain!).Security.Known.Contains(far) &&
                    NavFollower.Horizontal(spy.Location - at) > 200f;
                if (!known) return false;
                foreach (SLaserTrigger laser in new[] { near, far })
                    Assert.False(SpySecurity.Active(laser) && SpySecurity.Covers(laser, spy.Location, spy.CollisionRadius, spy.CollisionHeight), $"seed {seed}: walked into it\n{Log(s.Spy)}");
                return !SpySecurity.Active(near) && !SpySecurity.Active(far);
            }, 12f);
            if (!known || SpySecurity.Active(near) || SpySecurity.Active(far)) continue;
            Assert.Equal(1, s.Spy.Gadgets.ChaffsDropped);
            through++;
        }

        Assert.True(through > 2, $"{through} got through");
    }

    [Theory]
    [InlineData(500f)]
    [InlineData(800f)]
    public void AChaffFiredAheadComesToRestWhereItWasMeantTo(float far)
    {
        using BotScene s = Scene();
        s.Release(s.Spy);
        Assert.True(Straight(s, far, out FVector at, out FVector way), "no straight way");
        SLaserTrigger laser = Beam(s, at, way);
        SpyGadgets gadgets = s.Spy.Gadgets;
        FVector crossing = at + new FVector(0f, 0f, AiK.SpyCrouchHeight);
        Assert.True(gadgets.AimChaff(s.Spy.Pawn!, laser, crossing, out _, out _), "no throw");
        gadgets.FireChaff(laser, crossing, s.Now);
        SProjChaffe? shot = null;
        FVector rest = default;
        s.Until(() =>
        {
            foreach (SProjChaffe c in s.World.Level.DynamicActors<SProjChaffe>()) shot = c;
            if (shot is { bDeleteMe: false }) rest = shot.Location;
            return !SpySecurity.Active(laser);
        }, 8f);
        Assert.False(SpySecurity.Active(laser), $"burst {(rest - laser.Location).Size():0} uu off, {gadgets.Active} {s.Spy.Status}\n{Log(s.Spy)}");
        Assert.Equal(1, gadgets.ChaffsFired);
        Assert.InRange((rest - laser.Location).Size(), 0f, SpySecurity.ChaffReach + 25f);
    }

    /// <summary>With a beam far down his way some spies fire at it from there. All of them get through unnoticed.</summary>
    [Fact]
    public void SpiesPlanAheadForABeamOnTheirRoute()
    {
        int fired = 0, dropped = 0;
        for (ulong seed = 9; seed < 17; seed++)
        {
            using BotScene s = Scene(seed);
            s.Release(s.Spy);
            if (!Straight(s, 620f, out FVector at, out FVector way)) continue;
            SLaserTrigger laser = Beam(s, at, way);
            var spy = (SPawnAttaque)s.Spy.Pawn!;
            s.Until(() =>
            {
                Assert.False(SpySecurity.Active(laser) && SpySecurity.Covers(laser, spy.Location, spy.CollisionRadius, spy.CollisionHeight), $"walked into it\n{Log(s.Spy)}");
                return !SpySecurity.Active(laser);
            }, 12f);
            fired += s.Spy.Gadgets.ChaffsFired;
            dropped += s.Spy.Gadgets.ChaffsDropped;
        }

        Assert.True(fired > 0, $"nobody fired ahead, {dropped} dropped one");
    }

    [Fact]
    public void ALaserMineAcrossTheWayIsLockedToo()
    {
        using BotScene s = Scene();
        var mine = s.World.Level.SpawnActor(new SMineLaser { bMineDefenseur = true }, s.Spy.Pawn!.Location + new FVector(0f, 0f, 20f), default)!;
        s.Step(0.2f);
        Assert.True(SpySecurity.Active(mine));
        mine.eventSetLockedByChaff(10f);
        Assert.False(SpySecurity.Active(mine));
    }
}
