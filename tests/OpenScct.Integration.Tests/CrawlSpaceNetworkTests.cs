using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Game.Svm;
using OpenScct.Net;
using OpenScct.Net.Moves;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>A spy crawls under the half raised door of the synthetic box (docs/CRAWLSPACES.md), over real links.</summary>
public sealed class CrawlSpaceNetworkTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "openscct-crawl-net-" + Guid.NewGuid().ToString("N"));

    private sealed class Hands : BotBrain
    {
        public BotInput Input;

        public override BotInput Think(BotContext context) => Input;
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    /// <summary>The box with its door stopped 80 uu above the floor and a crawlspace under it.</summary>
    internal static void WriteMap(string target)
    {
        string source = Path.Combine(RubberBandRun.RepoRoot, "fixtures", "testbox");
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }

        string path = Path.Combine(target, "sim", "gameplay.json");
        JsonNode gameplay = JsonNode.Parse(File.ReadAllBytes(path))!;
        JsonArray actors = gameplay["actors"]!.AsArray();
        JsonNode door = actors.Single(a => (string)a!["id"]! == "Mover0")!["props"]!;
        door["Location"]!["Z"] = 80.0;
        door["BasePos"]!["Z"] = 80.0;
        actors.Single(a => (string)a!["id"]! == "Trigger0")!["props"]!["Location"]!["Z"] = -2000.0;
        actors.Add(JsonNode.Parse("""
            {"class":"Svm.CrawlSpace","id":"CrawlSpace0","props":{"Location":{"X":1280,"Y":512,"Z":0},
             "Rotation":{"Pitch":0,"Yaw":0,"Roll":0},"Length":32,"Width":128,"Height":80}}
            """));
        File.WriteAllText(path, gameplay.ToJsonString());
        string manifestPath = Path.Combine(target, "manifest.json");
        JsonNode manifest = JsonNode.Parse(File.ReadAllBytes(manifestPath))!;
        SvMapHashes hashes = SvMapHash.HashMap(target);
        SvMapFileDigest digest = hashes.Files.Single(f => f.Path == "sim/gameplay.json");
        manifest["formatVersion"] = "1.2.0";
        manifest["files"]!["sim/gameplay.json"]!["size"] = digest.Size;
        manifest["files"]!["sim/gameplay.json"]!["sha256"] = digest.Sha256;
        manifest["hashes"]!["sim"] = hashes.Sim;
        File.WriteAllText(manifestPath, manifest.ToJsonString());
    }

    [Theory]
    [InlineData("A", NetProfile.Enhanced)]
    [InlineData("200", NetProfile.Enhanced)]
    [InlineData("D", NetProfile.Enhanced)]
    [InlineData("100", NetProfile.Stock)]
    public void TheOwnerPredictsTheCrawlAndTheOthersSeeIt(string link, NetProfile profile)
    {
        WriteMap(Path.Combine(_folder, MapCatalog.TestBox));
        var maps = new MapCatalog(_folder);
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 77, SimLinkProfile.Get(link));
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Maps = maps, Classes = WalkerRig.Classes, Profile = profile,
            Bots = [new("Spy", BotTeam.Spy, () => new Hands()), new("Merc", BotTeam.Merc, () => new Hands())],
        }, network.Bind, "server", 0);
        long frame = 0;
        void Tick()
        {
            clock.AdvanceTo(VirtualClock.TickToMicroseconds(++frame, Sim.Hz));
            match.Step(clock.NowMicroseconds);
        }

        for (int i = 0; i < 900; i++) Tick();
        BotClient spy = match.Bots[0], merc = match.Bots[1];
        var hands = (Hands)spy.Brain;
        SPlayerController server = match.ServerController(spy)!;
        Assert.Single(match.Server.World.Level.GetService<CrawlField>()!.Spaces);
        Assert.Single(spy.Session.World.Level.GetService<CrawlField>()!.Spaces);

        // Walk to the front of the door as a player does, then crouch.
        SBasePawn body = (SBasePawn)server.Pawn!;
        void Go(FVector to, int ticks)
        {
            for (int i = 0; i < ticks && (to - body.Location).Size2D() > 20f; i++)
            {
                FVector d = to - spy.Controller!.Pawn!.Location;
                hands.Input = new BotInput { BT_Up = 1, FastSpeed = true, View = new FRotator(0, new FVector(d.X, d.Y, 0f).Rotation().Yaw, 0) };
                Tick();
            }

            hands.Input = default;
        }

        Go(new FVector(1100f, 512f, 0f), 1800);
        for (int i = 0; i < 60; i++) Tick();
        for (int tap = 0; tap < 3 && !body.bIsCrouched; tap++)
        {
            hands.Input = new BotInput { bCrouch = 1 };
            for (int i = 0; i < 4; i++) Tick();
            hands.Input = default;
            for (int i = 0; i < 90; i++) Tick();
        }

        Assert.True(body.bIsCrouched, $"at {body.Location} in {server.GetStateName()}");

        var bridge = (NetMovementBridge)spy.Session.World.Level.GetService<IMovementNet>()!;
        ClientMoves moves = bridge.EndpointOf(spy.Controller!)!.Client!;
        int corrections = moves.CorrectionsApplied;
        int served = 0, owned = 0, seen = 0, lowSeen = 0;
        float largest = 0f;
        for (int i = 0; i < 900 && body.Location.X < 1400f; i++)
        {
            hands.Input = new BotInput { BT_Up = 1, FastSpeed = true, View = default(FRotator) };
            int before = moves.CorrectionsApplied;
            Tick();
            if (moves.CorrectionsApplied != before && moves.UpdatingSMove is { } saved)
                largest = MathF.Max(largest, (moves.vUpdateLocation - saved.SavedLocation).Size());
            if (body.IsCrawling) served++;
            if (((SBasePawn)spy.Controller!.Pawn!).IsCrawling) owned++;
            if (merc.Session.Driver.FindActorByNetGuid((uint)body.ActorId) is SBasePawn { IsCrawling: true } other)
            {
                seen++;
                if (other.CrawlBlend > 0.9f) lowSeen++;
                Assert.InRange(other.Feet.Z, -2f, 8f);
            }
        }

        string what = $"served {served}, owned {owned}, seen {seen} ({lowSeen} down), corrections {moves.CorrectionsApplied - corrections}, largest {largest:F1}, at {body.Location}";
        TestContext.Current.TestOutputHelper?.WriteLine(link + ": " + what);
        Assert.True(body.Location.X >= 1400f && !body.IsCrawling && body.bIsCrouched, what);
        Assert.True(served > 30 && Math.Abs(served - owned) < 40 && seen > served / 2 && lowSeen > 0, what);
        Assert.True(largest < 16f, what);
        for (int i = 0; i < 90; i++) Tick();
        Assert.False(((SBasePawn)merc.Session.Driver.FindActorByNetGuid((uint)body.ActorId)!).IsCrawling);
    }

    /// <summary>The player's converted characters: SVM_CONTENT, or a checkout's own.</summary>
    internal static string? Characters() =>
        Environment.GetEnvironmentVariable(ContentPaths.EnvironmentVariable) is { } root && Directory.Exists(Path.Combine(root, "shared", "chars", "SPerso"))
            ? Path.Combine(root, "shared", "chars")
            : MapCatalog.CreateDefault().FindCharacterContent();

    /// <summary>With the converted characters: every hit zone of the crawling body lies under the lowest ceiling, and none under the floor.</summary>
    [Fact]
    public void TheCrawlingBodyFitsUnderTheLowestCeiling()
    {
        string? chars = Characters();
        Assert.SkipWhen(chars is null, "The converted character clips are not installed.");
        var floor = new OpenScct.Physics.Collision.CollisionDataBuilder();
        floor.AddBox(new FVector(-3000, -3000, -64), new FVector(3000, 3000, 0));
        PawnRig rig = PawnRig.Create(PawnTeam.Spy, floor.Build(), null, new PawnRigOptions { CharacterContentDir = chars });
        rig.Place(new FVector(0, 0, 89.5f), default, default, false);
        rig.WaitStill(120);
        Assert.True(rig.SetCrouched(true));
        IPillPose pose = RollPillPose.FromContent(chars);
        rig.Pawn.SetCrawling(true);
        var pills = new System.Collections.Generic.List<PillShape>();
        var lows = new float[16];
        float top = 0f, bottom = 100f, front = 0f, rear = 0f;
        for (int i = 0; i < 240; i++)
        {
            rig.Pawn.Velocity = new FVector(i < 120 ? 0f : Crawling.Speed, 0f, 0f);
            Game.Animation.CrawlPose.Advance(rig.Pawn, Sim.DeltaTime);
            if (i < 40) continue;
            pills.Clear();
            pose.GetPills(rig.Pawn, pills);
            foreach (PillShape p in pills)
            {
                top = MathF.Max(top, MathF.Max(p.A.Z, p.B.Z) + p.Radius - rig.Pawn.Feet.Z);
                lows[p.Pill] = MathF.Min(lows[p.Pill], MathF.Min(p.A.Z, p.B.Z) - rig.Pawn.Feet.Z);
                bottom = MathF.Min(bottom, MathF.Min(p.A.Z, p.B.Z) - rig.Pawn.Feet.Z);
                front = MathF.Max(front, MathF.Max(p.A.X, p.B.X) + p.Radius - rig.Pawn.Location.X);
                rear = MathF.Min(rear, MathF.Min(p.A.X, p.B.X) - p.Radius - rig.Pawn.Location.X);
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"top {top:F1}, bottom {bottom:F1}, front {front:F1}, rear {rear:F1}, lowest by zone {string.Join(" ", lows.Select(l => l.ToString("F0")))}");
        Assert.InRange(top, 45f, 78f);
        Assert.True(bottom > -2f, $"bottom {bottom}");
    }
}
