using System.Collections.Generic;
using OpenScct.Content;
using OpenScct.Content.Collision;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Movement;
using OpenScct.Physics.Collision;
using Xunit;
using static OpenScct.Game.Tests.AI.AiTestKit;

namespace OpenScct.Game.Tests.AI;

/// <summary>The short climbs added to a loaded graph (<see cref="NavHops"/>), planned and driven through the real physics.</summary>
public sealed class NavHopTests
{
    private static readonly FVector Min = V(-900f, -500f, -100f), Max = V(900f, 1000f, 700f);

    /// <summary>A block across the whole scene with its near side at y = 100, and an LG on that edge when asked.</summary>
    private static (CollisionDataBuilder Level, TraversalDoc? Ges) Block(float height, bool ledge, float depth = 800f)
    {
        CollisionDataBuilder level = Floor();
        level.AddBox(V(-3000f, 100f, 0f), V(3000f, 100f + depth, height));
        return (level, ledge ? Doc(Ge(0, GEKind.LG, V(-300f, 100f, height), V(300f, 100f, height))) : null);
    }

    private static AiWorld Hopped(PawnRig rig, TraversalDoc? ges, FVector? max = null)
    {
        AiWorld plain = World(rig, Min, max ?? Max, ges);
        CollisionWorld collision = rig.Collision!;
        IReadOnlyList<GERecord> list = ges?.Ges ?? [];
        var world = new AiWorld(rig.Level, collision, NavHops.Add(plain.SpyNav, collision, list, 0),
            NavHops.Add(plain.MercNav, collision, list, 0));
        AiWorld.Install(world);
        return world;
    }

    private static bool Leads(NavGraph graph, float height) =>
        float.IsFinite(graph.CostsFrom(graph.NearestNode(V(0f, -300f, 0f)))[graph.NearestNode(V(0f, 500f, height), 0f, 20f)]);

    [Theory]
    [InlineData(PawnTeam.Spy, false, AiK.SpyHopRise)]
    [InlineData(PawnTeam.Merc, false, AiK.MercHopRise)]
    [InlineData(PawnTeam.Spy, true, AiK.LedgeReach)]
    public void AStandingJumpGetsOntoWhatThePlannerTakes(PawnTeam team, bool ledge, float highest)
    {
        for (float height = 40f; ; height += 8f)
        {
            float h = height < highest ? height : highest;
            (CollisionDataBuilder level, TraversalDoc? ges) = Block(h, ledge);
            PawnRig rig = Rig(level, ges, V(0f, 40f, 0f), team);
            bool on = false;
            for (int i = 0; i < 300 && !on; i++)
            {
                rig.Step(new PlayerInputFrame { BT_Up = 1, FastSpeed = true, Jump = i == 20, View = new FRotator(0, 16384, 0) });
                on = rig.Pawn.Physics == EPhysics.PHYS_Walking && rig.Pawn.Location.Z - rig.Pawn.CollisionHeight > h - 10f;
            }

            Assert.True(on, $"{team} did not get onto {h} (LG {ledge})");
            if (h == highest) return;
        }
    }

    [Theory]
    [InlineData(PawnTeam.Spy, 110f, false)]
    [InlineData(PawnTeam.Merc, 60f, false)]
    [InlineData(PawnTeam.Merc, 76f, false)]
    [InlineData(PawnTeam.Spy, 96f, true)]
    [InlineData(PawnTeam.Spy, 128f, true)]
    [InlineData(PawnTeam.Spy, 180f, true)]
    [InlineData(PawnTeam.Spy, 324f, true)]
    public void ABotGetsOntoAStepTooHighToWalk(PawnTeam team, float height, bool ledge)
    {
        (CollisionDataBuilder level, TraversalDoc? ges) = Block(height, ledge);
        PawnRig rig = Rig(level, ges, V(0f, -300f, 0f), team);
        bool spy = team == PawnTeam.Spy;
        AiWorld plain = World(rig, Min, Max, ges);
        Assert.False(Leads(spy ? plain.SpyNav : plain.MercNav, height), "The stored graph already leads up.");
        var follower = new NavFollower(Hopped(rig, ges), spy);
        var trace = new List<string>();
        Assert.True(Follow(rig, follower, V(0f, 500f, height), 25f, trace), string.Join("\n", trace));
        Assert.Equal(1, follower.LinksDone);
        Assert.Equal(0, follower.LinksFailed);
    }

    [Theory]
    [InlineData(PawnTeam.Spy, 132f, false)]
    [InlineData(PawnTeam.Merc, 96f, false)]
    [InlineData(PawnTeam.Merc, 180f, true)]
    [InlineData(PawnTeam.Spy, 344f, true)]
    public void AStepOutOfReachGetsNoLink(PawnTeam team, float height, bool ledge)
    {
        (CollisionDataBuilder level, TraversalDoc? ges) = Block(height, ledge);
        AiWorld world = Hopped(Rig(level, ges, V(0f, -300f, 0f), team), ges);
        Assert.DoesNotContain((team == PawnTeam.Spy ? world.SpyNav : world.MercNav).Links, l => l.Kind == NavEdgeKind.HopUp);
    }

    [Fact]
    public void AStepUnderALowCeilingGetsNoLink()
    {
        (CollisionDataBuilder level, _) = Block(80f, false);
        level.AddBox(V(-3000f, -3000f, 190f), V(3000f, 3000f, 250f));
        AiWorld world = Hopped(Rig(level, null, V(0f, -300f, 0f)), null);
        Assert.DoesNotContain(world.SpyNav.Links, l => l.Kind == NavEdgeKind.HopUp);
    }

    [Fact]
    public void AStepTheGraphAlreadyLeadsToGetsNoLink()
    {
        // A running jump gets a spy this high (AddJumps).
        (CollisionDataBuilder level, _) = Block(60f, false);
        for (int i = 1; i <= 2; i++) level.AddBox(V(500f, 100f - 60f * (3 - i), 0f), V(800f, 101f, 20f * i));
        AiWorld world = Hopped(Rig(level, null, V(0f, -300f, 0f)), null);
        Assert.DoesNotContain(world.SpyNav.Links, l => l.Kind == NavEdgeKind.HopUp);
    }

    /// <summary>The gate of the spies' yard on Deftech: two climbable faces of 220 uu, too short for the builder's margin.</summary>
    [Fact]
    public void AShortFenceIsClimbed()
    {
        CollisionDataBuilder level = Floor();
        ushort material = level.AddMaterial(0, CollisionMaterialFlags.Climbable);
        level.AddBox(V(-3000f, 100f, 0f), V(-110f, 102f, 600f));
        level.AddBox(V(110f, 100f, 0f), V(3000f, 102f, 600f));
        level.AddBox(V(-110f, 100f, 0f), V(110f, 102f, 320f), material);
        TraversalDoc ges = Doc(Ge(0, GEKind.FENCE, V(-110f, 100f, 320f), V(110f, 100f, 320f)));
        PawnRig rig = Rig(level, ges, V(0f, -200f, 0f));
        var follower = new NavFollower(Hopped(rig, ges), true);
        var trace = new List<string>();
        Assert.True(Follow(rig, follower, V(0f, 500f, 0f), 40f, trace), string.Join("\n", trace));
        Assert.Equal(0, follower.LinksFailed);
    }

    [Fact]
    public void TheClimbsAreFoundOnceForAllMatchesOfAMap()
    {
        (CollisionDataBuilder level, _) = Block(110f, false);
        PawnRig rig = Rig(level, null, V(0f, -300f, 0f));
        NavGraph graph = World(rig, Min, Max).SpyNav;
        NavGraph wide = NavHops.Add(graph, rig.Collision!, [], 0);
        Assert.NotSame(graph, wide);
        Assert.Same(wide, NavHops.Add(graph, rig.Collision!, [], 0));
        Assert.Contains(wide.Links, l => l.Kind == NavEdgeKind.HopUp);
        Assert.DoesNotContain(graph.Links, l => l.Kind == NavEdgeKind.HopUp);
    }

    /// <summary>The mouth of Bank's vault duct: an edge of 84 uu, 214 up, between walls.</summary>
    [Fact]
    public void AnEdgeHardlyWiderThanTheBodyIsClimbedAtItsMiddle()
    {
        CollisionDataBuilder level = Floor();
        level.AddBox(V(-3000f, 100f, 0f), V(3000f, 900f, 214f));
        level.AddBox(V(-3000f, 100f, 214f), V(-42f, 900f, 900f));
        level.AddBox(V(42f, 100f, 214f), V(3000f, 900f, 900f));
        // A narrow passage has too few nodes to count: it opens into a hall.
        level.AddBox(V(-3000f, 900f, 0f), V(3000f, 2000f, 214f));
        TraversalDoc ges = Doc(Ge(0, GEKind.LG, V(-42f, 100f, 214f), V(42f, 100f, 214f)));
        PawnRig rig = Rig(level, ges, V(0f, -300f, 0f));
        AiWorld world = Hopped(rig, ges, V(900f, 1900f, 700f));
        var follower = new NavFollower(world, true);
        var trace = new List<string>();
        Assert.True(Follow(rig, follower, V(0f, 1200f, 214f), 30f, trace), string.Join("\n", trace));
        Assert.Equal(0, follower.LinksFailed);
    }

    /// <summary>A line whose upper end hangs in the air is taken where it passes over a roof.</summary>
    [Fact]
    public void AZipLineIsTakenWhereItPassesOverARoof()
    {
        CollisionDataBuilder level = Floor(4000f);
        level.AddBox(V(-300f, 600f, 0f), V(300f, 1200f, 800f));
        TraversalDoc ges = Doc(Ge(0, GEKind.ZL, V(0f, 0f, 1300f), V(0f, 3000f, 550f)));
        PawnRig rig = Rig(level, ges, V(0f, 700f, 800f));
        AiWorld world = Hopped(rig, ges, V(900f, 3200f, 1500f));
        Assert.InRange(world.SpyNav.CountLinks(NavEdgeKind.ZipLine), 1, 3);
        var follower = new NavFollower(world, true);
        var trace = new List<string>();
        Assert.True(Follow(rig, follower, V(0f, 2900f, 0f), 30f, trace), string.Join("\n", trace));
    }
}
