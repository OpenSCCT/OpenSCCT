using System;
using System.IO;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Animation;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using OpenScctGame.Play.Session;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>A lethal landing from a high fall, with lives left and on the life that decides the round.</summary>
public sealed class LethalFallNetworkTests
{
    private sealed class IdleBrain : BotBrain
    {
        public override BotInput Think(BotContext context) => new();
    }

    /// <summary>The converted characters of the content folder SVM_CONTENT names (read only), when it is set.</summary>
    private static string? ContentChars() =>
        Environment.GetEnvironmentVariable("SVM_CONTENT") is { Length: > 0 } root && Path.Combine(root, "shared", "chars") is var dir &&
        Directory.Exists(dir) ? dir : null;

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    public void ALethalFallPlaysTheFallingDeathForEveryoneBeforeTheResult(int victimIndex, int lives)
    {
        string? folder = WalkerRig.Maps.FindFolder(MapCatalog.TestBox);
        Assert.SkipWhen(folder is null, "TestBox content is required.");
        string? chars = PlayMapLoader.FindCharsDir(folder!) ?? ContentChars();
        Assert.SkipWhen(chars is null, "Converted character animations are required.");
        var animations = PawnAnimationSource.FromContent(chars!);
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 2931, SimLinkProfile.Get("100"));
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
            GameOptions = $"?GameMode=5?TimeLimit=0?LivesATT={lives}?LivesDEF={lives}?TimesRespawnsATT=10",
            Bots = [new("Spy", BotTeam.Spy, () => new IdleBrain()), new("Merc", BotTeam.Merc, () => new IdleBrain())],
        }, network.Bind, "server", 0);
        long frame = 0;
        void Tick()
        {
            clock.AdvanceTo(VirtualClock.TickToMicroseconds(++frame, Sim.Hz));
            match.Step(clock.NowMicroseconds);
        }
        for (int i = 0; i < 900; i++) Tick();
        void Install(Level level) => level.SetService(new MovementService(animations, level.GetService<MovementService>()?.Hooks));
        Install(match.Server.World.Level);
        foreach (BotClient bot in match.Bots) Install(bot.Session.World.Level);
        BotClient victim = match.Bots[victimIndex], viewer = match.Bots[1 - victimIndex];
        SPlayerController authority = match.ServerController(victim)!;
        SPlayerController owner = victim.Controller!;
        var source = Assert.IsAssignableFrom<SBasePawn>(authority.Pawn);
        var own = Assert.IsAssignableFrom<SBasePawn>(owner.Pawn);
        bool jumped = false;
        victim.Session.BeforeWorldTick += _ =>
        {
            if (!jumped) { jumped = true; owner.eventJump(); }
            else if (own.Physics == EPhysics.PHYS_Falling && own.Health > 0) owner.fZMaxFalling = own.Location.Z + 2500;
        };
        match.Server.BeforeWorldTick += _ =>
        {
            if (source.Physics == EPhysics.PHYS_Falling && source.Health > 0) authority.fZMaxFalling = source.Location.Z + 2500;
        };
        var landed = new Name("LandStXxBk2");
        int serverLanded = 0, ownerLanded = 0, viewerLanded = 0;
        long died = 0, ownerResult = 0, viewerResult = 0;
        SPlayerController watching = viewer.Controller!;
        for (int i = 0; i < 420; i++)
        {
            Tick();
            if (died == 0 && source.Health <= 0)
            {
                died = frame;
                // The outcome and the clock are settled in the tick of the death, before anything is shown.
                Assert.Equal(lives == 1, match.Server.Game!.bGameEnded);
                if (lives == 1)
                {
                    Assert.Equal(1 - victimIndex, match.Server.Game.GameReplicationInfo!.WinningTeam);
                    Assert.True(match.Server.Game.GameReplicationInfo.bStopCountDown);
                }
            }

            if (source.PawnAnim[0].Sequence == landed) serverLanded++;
            if (own.PawnAnim[0].Sequence == landed) ownerLanded++;
            if ((viewer.Session.Driver.FindActorByNetGuid((uint)source.ActorId) as SBasePawn)?.PawnAnim[0].Sequence == landed) viewerLanded++;
            if (ownerResult == 0 && owner.RoundResultShown) ownerResult = frame;
            if (viewerResult == 0 && watching.RoundResultShown) viewerResult = frame;
        }

        Assert.True(died > 0, "The fall was not lethal.");
        string seen = $"server {serverLanded}, owner {ownerLanded}, viewer {viewerLanded} ticks of {landed}; states {authority.GetStateName()}/{owner.GetStateName()}";
        Assert.True(serverLanded > 60 && ownerLanded > 60 && viewerLanded > 60, seen);
        Assert.True(owner.bBehindView, "The victim does not see his body.");
        if (lives > 1)
        {
            Assert.Equal((0L, 0L), (ownerResult, viewerResult));
            return;
        }

        Assert.True(owner.bGameEnded && authority.bGameEnded && watching.bGameEnded, seen);
        Assert.InRange(ownerResult - died, 140, 175);
        Assert.InRange(viewerResult - died, 140, 175);
        Assert.InRange(ownerResult - viewerResult, -15, 15);
        Assert.InRange(owner.fGrabDate - watching.fGrabDate, -0.5f, 0.5f);
        Assert.Equal(1 - victimIndex, owner.GameReplicationInfo!.WinningTeam);
    }
}
