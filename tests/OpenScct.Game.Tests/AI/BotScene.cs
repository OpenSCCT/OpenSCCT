using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenScct.Bots;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>
/// A server with bots only, for staged situations: every bot is held (idle input) until a test lets it play, and
/// pawns are put where the situation wants them. The same seed gives the same run.
/// </summary>
internal sealed class BotScene : IDisposable
{
    /// <summary>The checkout's maps, with the converted maps of SVM_CONTENT when it is set (read only).</summary>
    public static readonly MapCatalog Maps = Catalog();

    internal static readonly AiNavCache Nav = new();

    private BotScene(AiBotMatch match) => Match = match;

    /// <summary>The floor node the first merc spawned on: scenes are staged where he can walk to.</summary>
    private int _home;

    public AiBotMatch Match { get; }

    public AiWorld World => Match.Bots.World!;

    public float Now => World.Now;

    public IReadOnlyList<AiController> Mercs { get; private set; } = [];

    public IReadOnlyList<AiController> Spies { get; private set; } = [];

    public AiController Merc => Mercs[0];

    public AiController Spy => Spies[0];

    public MercAi MercBrain => (MercAi)Merc.Brain!;

    private static MapCatalog Catalog()
    {
        var roots = new List<string>();
        if (Environment.GetEnvironmentVariable("SVM_CONTENT") is { Length: > 0 } content) roots.Add(Path.Combine(content, "svmap"));
        roots.AddRange(MapCatalog.CreateDefault().Roots);
        return new MapCatalog(roots.ToArray());
    }

    public static bool Has(string map) => Maps.FindFolder(map) is not null;

    /// <summary>A match of <paramref name="spies"/> and <paramref name="mercs"/>, all spawned, walking and held.</summary>
    public static BotScene Start(int spies = 1, int mercs = 1, AiDifficulty? difficulty = null, ulong seed = 9,
        string map = MapCatalog.TestBox, Action<GameReplicationInfo>? rules = null, AiStyle? style = null, BotGear? gear = null, BotGear? spyGear = null,
        bool variedKits = false)
    {
        Assert.SkipUnless(Has(map), $"The map {map} is not in this checkout (SVM_CONTENT names converted maps).");
        difficulty ??= AiDifficulty.For(AiSkill.Hard);
        var bots = new List<ServerBotSpec>();
        for (int i = 0; i < spies; i++) bots.Add(new ServerBotSpec("SpyBot" + (i + 1), 0, difficulty) { Gear = spyGear, VariedKit = variedKits });
        for (int i = 0; i < mercs; i++) bots.Add(new ServerBotSpec("MercBot" + (i + 1), 1, difficulty) { Style = style, Gear = gear, VariedKit = variedKits });
        var scene = new BotScene(new AiBotMatch(new AiBotMatchSettings
        {
            Map = map, Bots = bots, Seed = seed, Classes = NetClasses.Create(), Maps = Maps, Nav = Nav,
        }));
        AiBotMatch match = scene.Match;
        match.Bots.LoginAll();
        foreach (AiController bot in match.Bots.Bots) bot.Held = true;
        rules?.Invoke(match.Host.Game!.GameReplicationInfo!);
        while (match.Frame < 40 * Sim.Hz && !match.Bots.Bots.All(Walking)) match.Step();
        Assert.True(match.Bots.Bots.Count == bots.Count && match.Bots.Bots.All(Walking), "The bots did not all spawn and walk.");
        scene.Spies = match.Bots.Bots.Where(b => b.Pawn is SPawnAttaque || b.Controller.Pawn is SPawnAttaque).ToArray();
        scene.Mercs = match.Bots.Bots.Where(b => b.Controller.Pawn is SPAWNDEFENSE).ToArray();
        SBasePawn first = scene.Merc.Controller.SBPawn!;
        scene._home = scene.World.MercNav.NearestNode(first.Location, first.CollisionHeight);
        scene.TakePawns();
        return scene;
    }

    /// <summary>One tick takes the pawns into the bots. A held bot does not look.</summary>
    private void TakePawns()
    {
        foreach (AiController bot in Match.Bots.Bots) bot.Held = false;
        Match.Step();
        foreach (AiController bot in Match.Bots.Bots) bot.Held = true;
    }

    /// <summary>
    /// False when a staged place has killed somebody, as an active damage volume does. The bots then have their new
    /// pawns, so the next place is not staged with a body.
    /// </summary>
    public bool Survived()
    {
        if (Match.Bots.Bots.All(b => b.Pawn is { Health: > 0 })) return true;
        Assert.True(Until(() => Match.Bots.Bots.All(Walking), 40f), "The bots did not respawn.");
        TakePawns();
        return false;
    }

    public static bool Walking(AiController b) => b.Controller.Pawn is { Health: > 0 } &&
        b.Controller.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal);

    public void Step(float seconds, Action? eachTick = null)
    {
        long until = Match.Frame + (long)(seconds * Sim.Hz);
        while (Match.Frame < until)
        {
            Match.Step();
            eachTick?.Invoke();
        }
    }

    /// <summary>Steps until <paramref name="done"/> or <paramref name="seconds"/> pass; true when it came.</summary>
    public bool Until(Func<bool> done, float seconds)
    {
        long until = Match.Frame + (long)(seconds * Sim.Hz);
        while (Match.Frame < until)
        {
            Match.Step();
            if (done()) return true;
        }

        return false;
    }

    /// <summary>Puts a pawn on the floor point <paramref name="floor"/>, still, looking along <paramref name="yaw"/>.</summary>
    public bool Put(AiController bot, FVector floor, int yaw)
    {
        SBasePawn pawn = bot.Pawn!;
        if (!pawn.SetLocation(floor + new FVector(0f, 0f, pawn.CollisionHeight + 2f))) return false;
        pawn.Velocity = default;
        pawn.Rotation = new FRotator(0, yaw & 0xFFFF, 0);
        bot.Controller.SetViewRotation(new FRotator(0, yaw & 0xFFFF, 0));
        return true;
    }

    /// <summary>
    /// The merc and the spy <paramref name="near"/> to <paramref name="far"/> uu apart on standing floor nodes with an
    /// open line, the merc facing the spy. The pick follows <paramref name="pick"/>.
    /// </summary>
    public bool Pair(float near, float far, int pick, bool facing = true, float maxStep = 8f)
    {
        NavGraph graph = World.MercNav;
        SimRandom random = World.Level.World.CreateRandom(9000 + pick, 3);
        var around = new List<int>();
        var lift = new FVector(0f, 0f, 150f);
        // Nodes a merc can walk to from where he spawned.
        var costs = new float[graph.NodeCount];
        graph.CostsFrom(_home, costs.AsSpan());
        for (int tries = 0; tries < 4000; tries++)
        {
            int a = random.Rand(graph.NodeCount);
            if (!float.IsFinite(costs[a]) || !graph.Node(a).Standing) continue;
            FVector merc = graph.Node(a).Floor;
            around.Clear();
            graph.NodesNear(merc, far, around);
            if (around.Count == 0) continue;
            int b = around[random.Rand(around.Count)];
            FVector spy = graph.Node(b).Floor;
            if (!graph.Node(b).Standing || !float.IsFinite(costs[b]) || (spy - merc).Size() < near || MathF.Abs(spy.Z - merc.Z) > maxStep ||
                !World.LineOpen(merc + lift, spy + lift) || !World.LineOpen(merc + lift, spy + new FVector(0f, 0f, 30f))) continue;
            int yaw = NavFollower.YawTo(merc, spy);
            if (!Put(Merc, merc, facing ? yaw : yaw + 32768) || !Put(Spy, spy, yaw + 16384)) continue;
            Step(0.7f);
            if (Survived() && Walking(Merc) && Walking(Spy) && (Merc.Pawn!.Location - Spy.Pawn!.Location).Size() > near - 30f) return true;
        }

        return false;
    }

    /// <summary>The spy down where he stands, as a taser or gas knocks out (7 s on the ground).</summary>
    public bool KnockOut(AiController bot)
    {
        bot.Controller.eventMirrorState(new Name("s_FallDown"), new Name("DIE_InPlace"));
        return Until(() => bot.Pawn is { bCanBeTerminated: true }, 9f);
    }

    /// <summary>The merc has just seen the spy where he is (what a fight before the staged moment gives).</summary>
    public void Seen() => Merc.Memory.Observe(Spy.Pawn!, new AiSighting(true, 1f, 1f, 1f, true), Now, 1f, Merc.Difficulty);

    public void Release(params AiController[] bots)
    {
        foreach (AiController bot in bots) bot.Held = false;
    }

    public void Dispose() => Match.Dispose();
}
