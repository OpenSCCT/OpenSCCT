using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>
/// Ways closed by things that break (docs/AI.md): Factory's boarded windows, which a spy's Shocker opens, and its
/// wooden doors, which take a rifle. Taken for walls, they left the spies two of the map's eight objectives.
/// </summary>
[Collection(AiMatchCollection.Name)]
public sealed class BoardedWayTests(ITestOutputHelper output)
{
    /// <summary>Outside the window into the digger room, and outside that room's door.</summary>
    private static readonly FVector WindowSide = new(-3455f, -5487f, -127.9f);
    private static readonly FVector DoorSide = new(-3455f, -5839f, -127.9f);

    private static SComputerObjectiveTrigger Digger(BotScene s) =>
        s.World.Terminals.OrderBy(t => (t.Location - new FVector(-2793f, -4648f, -48f)).Size()).First();

    private static float Cost(BotScene s, bool spy, FVector from, SComputerObjectiveTrigger to, bool open)
    {
        NavGraph g = spy ? s.World.SpyNav : s.World.MercNav;
        var links = new HashSet<int>(s.World.BadLinks(spy));
        var edges = new HashSet<int>(s.World.BadEdges(spy));
        if (!open)
        {
            links.UnionWith(s.World.BoardedLinks(spy));
            edges.UnionWith(s.World.BoardedEdges(spy));
        }

        float[] costs = g.CostsFrom(g.NearestNode(from), badLinks: links, badEdges: edges);
        var near = new List<int>();
        g.NodesNear(to.Location, 180f, near);
        return near.Count == 0 ? float.PositiveInfinity : near.Min(n => costs[n]);
    }

    [Fact]
    public void FactorysBoardsAndDoorsAreWaysForThoseWhoCanBreakThem()
    {
        using BotScene s = BotScene.Start(map: "FAC05");
        SComputerObjectiveTrigger digger = Digger(s);
        Assert.False(float.IsFinite(Cost(s, true, WindowSide, digger, open: false)));
        Assert.True(float.IsFinite(Cost(s, true, WindowSide, digger, open: true)));
        Assert.False(float.IsFinite(Cost(s, false, DoorSide, digger, open: false)));
        Assert.True(float.IsFinite(Cost(s, false, DoorSide, digger, open: true)));

        // A spy cannot shoot the wooden doors down, so they stay shut for spies until a merc has.
        NavOpening door = s.World.ClosedWays(true).First(w => !w.CanBreak);
        Assert.Contains(door.Edge, s.World.BadEdges(true));
        foreach (SGamePlayObject board in door.Boards)
            board.eventTakeDamage(1000, s.Merc.Pawn, board.Location, default, SDamageType.SDTBase);
        s.Step(0.2f);
        Assert.DoesNotContain(door.Edge, s.World.BadEdges(true));
        Assert.DoesNotContain(s.World.ClosedWays(false), w => w.Boards.SequenceEqual(door.Boards));
    }

    [Fact]
    public void TheWallFactorysDiggerBreaksIsAWayOnceItHasFallen()
    {
        using BotScene s = BotScene.Start(map: "FAC05");
        SGamePlayObject? wall = null;
        foreach (SGamePlayObject o in s.World.Level.AllActors<SGamePlayObject>()) if (o.Tag == new Name("wall_out")) wall = o;
        Assert.NotNull(wall);
        FVector inFront = new(-4513f, -6700f, -128f), behind = new(-4513f, -7000f, -128f);
        foreach (bool spy in new[] { true, false })
        {
            NavGraph graph = s.World.NavFor(spy);
            int[] ways = s.World.ClosedWays(spy).Where(w => w.ByEvent && w.Boards.Contains(wall)).Select(w => w.Edge).ToArray();
            Assert.NotEmpty(ways);
            Assert.All(ways, way => Assert.Contains(way, s.World.BadEdges(spy)));
            Assert.True(float.IsFinite(graph.CostsFrom(graph.NearestNode(inFront))[graph.NearestNode(behind)]));
        }

        wall.eventTrigger(null, null);
        s.Step(0.2f);
        foreach (bool spy in new[] { true, false }) Assert.DoesNotContain(s.World.ClosedWays(spy), w => w.Boards.Contains(wall));
        var follower = new NavFollower(s.World, false);
        Assert.True(s.Put(s.Merc, inFront, 0));
        Assert.True(follower.SetGoal(s.Merc.Pawn!, behind));
    }

    [Theory]
    [InlineData(9ul)]
    [InlineData(10ul)]
    [InlineData(11ul)]
    public void ASpyShocksTheBoardsAndHopsThroughTheWindow(ulong seed)
    {
        using BotScene s = BotScene.Start(map: "FAC05", seed: seed);
        s.Put(s.Merc, s.World.MercNav.Node(s.World.MercNav.NearestNode(new FVector(2000f, -7000f, -100f))).Floor, 0);
        Assert.True(s.Put(s.Spy, WindowSide, 0));
        foreach (SComputerObjectiveTrigger other in s.World.Terminals) other.bLocked = !ReferenceEquals(other, Digger(s));
        s.Spy.Held = false;
        bool inside = s.Until(() => ((SpyAi)s.Spy.Brain!).WaysOpened > 0 && s.Spy.Pawn!.Location.X > -3120f, 30f);
        output.WriteLine($"at {s.Match.Frame / Sim.Hz} s: {s.Spy.Brain!.Status}, opened {((SpyAi)s.Spy.Brain).WaysOpened}, at {s.Spy.Pawn!.Location}");
        Assert.True(inside, "The spy did not get in.");
        Assert.True(s.Until(() => s.Spy.Pawn!.WeaponLoaded == 0, 5f), "The Shocker stayed out.");
    }

    [Theory]
    [InlineData(9ul)]
    [InlineData(10ul)]
    public void AMercShootsTheDoorDownToAnswerAnAlarm(ulong seed)
    {
        using BotScene s = BotScene.Start(map: "FAC05", seed: seed);
        SComputerObjectiveTrigger digger = Digger(s);
        FVector inside = s.World.SpyNav.Node(s.World.SpyNav.NearestNode(digger.Location + new FVector(0f, -90f, 0f))).Floor;
        Assert.True(s.Put(s.Merc, DoorSide, 0));
        Assert.True(s.Put(s.Spy, inside, 16384));
        s.Merc.Held = false;
        s.Spy.Held = false;
        bool got = s.Until(() => s.MercBrain.WaysOpened > 0 && s.Merc.Pawn!.Location.X > -3150f, 40f);
        output.WriteLine($"at {s.Match.Frame / Sim.Hz} s: {s.MercBrain.Status}, opened {s.MercBrain.WaysOpened}, at {s.Merc.Pawn!.Location}, spy {s.Spy.Brain!.Status}");
        Assert.True(got, "The merc did not get in.");
    }
}
