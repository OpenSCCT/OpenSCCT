using System;
using System.Collections.Generic;
using System.IO;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Movement;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using Xunit;
using static OpenScct.Game.Tests.Movement.MovementTestKit;
using static OpenScct.Game.Tests.Movement.MovesetTestKit;

namespace OpenScct.Game.Tests.Team;

/// <summary>
/// The second part of a co-op boost with a bot (spec/movement/coop.md, hoist): boosted by the player it hangs with its
/// legs bent up until he has climbed over it; having boosted the player it climbs over him. The real clips carry the
/// moves, so these need the converted characters (.content, or the content SVM_CONTENT names).
/// </summary>
public sealed class TeamHoistTests(ITestOutputHelper output)
{
    private static readonly PlayerInputFrame Coop = new() { CoopMove = true };
    private static readonly PlayerInputFrame Forward = new() { BT_Up = 1, FastSpeed = true };

    private static PawnRigOptions? Characters()
    {
        if (ContentOptions() is { } local) return local;
        return Environment.GetEnvironmentVariable("SVM_CONTENT") is { Length: > 0 } content &&
            Path.Combine(content, "shared", "chars") is var dir && Directory.Exists(dir)
            ? new PawnRigOptions { CharacterContentDir = dir } : null;
    }

    private sealed class Scene
    {
        public required PawnRig Rig { get; init; }
        public required RigMate Mate { get; init; }
        public required AiController Bot { get; init; }
        public List<string> Trace { get; } = [];
        public int KeyPresses { get; private set; }
        public int KeyPressesWhileReady { get; private set; }
        public int HeldKeysWhileReady { get; private set; }

        public string Bots => Mate.Controller.GetStateName().ToString();
        public string Player => Rig.Controller.GetStateName().ToString();

        public bool Run(float seconds, Func<bool> done, PlayerInputFrame player = default)
        {
            string last = "";
            for (int i = 0; i < (int)(seconds * Sim.Hz); i++)
            {
                bool ready = Mate.Pawn.bReadyForHoistClimb;
                Bot.Tick();
                AiInput a = Bot.LastInput;
                bool key = a.Command1 == AiCommand.PerformCoopMvt || a.Command2 == AiCommand.PerformCoopMvt;
                if (key) KeyPresses++;
                if (key && ready) KeyPressesWhileReady++;
                if (ready && Bot.TeamPlay.Status.Contains("OfferHoist") && (a.BT_Up | a.BT_Down | a.BT_Left | a.BT_Right | a.bUsing | a.bFireMode) != 0) HeldKeysWhileReady++;
                Mate.Input = new PlayerInputFrame
                {
                    BT_Up = a.BT_Up, BT_Down = a.BT_Down, BT_Left = a.BT_Left, BT_Right = a.BT_Right, bCrouch = a.bCrouch,
                    bRoll = a.bRoll, bUsing = a.bUsing, bFireMode = a.bFireMode, bUseBackToWall = a.bUseBackToWall,
                    View = a.View, FastSpeed = a.FastSpeed,
                };
                Rig.Step(player);
                string s = $"bot {Bot.TeamPlay.Goal} {Bots} | player {Player}";
                if (s != last) Trace.Add($"{Rig.Level.TimeSeconds:F2} {s} bot at {Mate.Pawn.Location} player at {Rig.Pawn.Location}");
                last = s;
                if (done()) return true;
            }

            return false;
        }

        public string Story => string.Join("\n", Trace);
    }

    /// <summary>A 512 uu wall with floor on top; the player at <paramref name="player"/>, the bot at <paramref name="bot"/>.</summary>
    private static Scene Start(FVector player, int playerYaw, FVector bot)
    {
        PawnRigOptions? options = Characters();
        Assert.SkipWhen(options is null, "the converted characters (root tracks) are in neither .content nor SVM_CONTENT");
        CollisionDataBuilder b = Floor();
        b.AddBox(V(-500f, 100f, 0f), V(500f, 700f, 512f));
        TraversalDoc ges = Doc(Ge(0, GEKind.LG, V(-500f, 100f, 512f), V(500f, 100f, 512f)));
        PawnRig rig = PawnRig.Create(PawnTeam.Spy, b.Build(), ges, options!);
        rig.Place(V(player.X, player.Y, player.Z + 89.5f), new FRotator(0, playerYaw, 0), new FRotator(0, playerYaw, 0), false);
        rig.SetFastSpeed(true);
        OpenScct.Game.Equipment.CombatEquipment.Install(rig.Level);
        RigMate mate = rig.AddMate(PawnTeam.Spy, bot, 16384);
        InteractionMenuRules.EnsureManager(rig.Controller);
        InteractionMenuRules.EnsureManager(mate.Controller);
        AiWorld world = OpenScct.Game.Tests.AI.AiTestKit.World(rig, V(-1500f, -1500f, -100f), V(1500f, 1500f, 800f), ges);
        rig.Hold(NoInput, 60);
        return new Scene { Rig = rig, Mate = mate, Bot = new AiController(world, mate.Controller, AiDifficulty.For(AiSkill.Normal), 0) };
    }

    /// <summary>The player boosts the bot, which then hangs from the ledge.</summary>
    private static Scene BotBoosted()
    {
        Scene s = Start(V(0f, 55f, 0f), -16384, V(-300f, -400f, 0f));
        s.Rig.Step(Coop);
        Assert.True(s.Run(5f, () => s.Rig.Pawn.bReadyForShortLadder), s.Player);
        Assert.True(s.Run(25f, () => s.Mate.Controller.IsInState(MovementStateNames.OnLedge)), s.Story);
        return s;
    }

    /// <summary>He walks on once he is up, or stays where the climb left him, right at the edge.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BoostedByThePlayerItHangsForHimOnceAndHoldsStillUntilHeIsUp(bool walksOn)
    {
        Scene s = BotBoosted();
        int keys = s.KeyPresses;
        Assert.True(s.Run(4f, () => s.Mate.Pawn.bReadyForHoistClimb), s.Story);
        Assert.Equal(keys + 1, s.KeyPresses);
        FVector hang = s.Mate.Pawn.Location;
        // The player takes his time: the bot stays exactly as it is.
        Assert.False(s.Run(5f, () => !s.Mate.Pawn.bReadyForHoistClimb), s.Story);
        Assert.Equal(0, s.KeyPressesWhileReady);
        Assert.Equal(0, s.HeldKeysWhileReady);
        Assert.True((s.Mate.Pawn.Location - hang).Size() < 1f);
        // He turns to the wall and climbs.
        s.Rig.Teleport(V(hang.X, hang.Y - 130f, 0f), 16384);
        s.Run(0.3f, () => false);
        Assert.Equal(SPlayerController.CA_HoistClimb, s.Rig.Controller.CheckIfCanInteractWithMate(out _, true));
        s.Rig.Step(Coop);
        bool up = s.Run(12f, () => s.Rig.Controller.IsInState(MovementStateNames.s_PlayerWalkingCr0H) && s.Rig.Pawn.Location.Z > 512f);
        output.WriteLine(s.Story);
        Assert.True(up, s.Story);
        if (walksOn) s.Run(1f, () => false, Forward);
        bool botUp = s.Run(12f, () => s.Mate.Pawn.Physics == EPhysics.PHYS_Walking && s.Mate.Pawn.Location.Z > 512f);
        output.WriteLine(s.Story);
        Assert.True(botUp, s.Story);
        s.Run(0.2f, () => false);
        Assert.Equal(1, s.Bot.TeamPlay.Done[(int)TeamGoal.OfferHoist]);
        Assert.Equal(keys + 1, s.KeyPresses);
    }

    [Theory]
    [InlineData("nobody comes")]
    [InlineData("walks away")]
    [InlineData("dies")]
    [InlineData("merc")]
    public void ItGivesUpAndClimbsOnWhenNobodyIsComing(string why)
    {
        Scene s = BotBoosted();
        Assert.True(s.Run(4f, () => s.Mate.Pawn.bReadyForHoistClimb), s.Story);
        int keys = s.KeyPresses;
        float asked = s.Rig.Level.TimeSeconds;
        switch (why)
        {
            case "walks away": s.Rig.Teleport(V(-1200f, -1200f, 0f), 0); break;
            case "dies": s.Rig.Pawn.Health = 0; break;
            case "merc":
                RigMate merc = s.Rig.AddMate(PawnTeam.Merc, V(400f, -400f, 0f), 16384);
                s.Bot.Memory.Observe(merc.Pawn, new AiSighting(true, 1f, 1f, 1f, true), s.Bot.World.Now, 1f, s.Bot.Difficulty);
                break;
        }

        bool up = s.Run(25f, () => s.Mate.Pawn.Physics == EPhysics.PHYS_Walking && s.Mate.Pawn.Location.Z > 512f);
        output.WriteLine(s.Story);
        Assert.True(up, s.Story);
        float took = s.Rig.Level.TimeSeconds - asked;
        if (why == "nobody comes") Assert.InRange(took, TeamHoistK.WaitSeconds, TeamHoistK.WaitSeconds + 5f);
        else Assert.True(took < 7f, $"{took:F1} s");
        // Let go with the stick, never with the key, and not offered again.
        Assert.Equal(keys, s.KeyPresses);
        Assert.False(s.Run(5f, () => s.Mate.Pawn.bReadyForHoistClimb));
        Assert.Equal(0, s.Bot.TeamPlay.Done[(int)TeamGoal.OfferHoist]);
    }

    [Fact]
    public void HavingBoostedThePlayerItStandsUpWaitsAndClimbsOverHim()
    {
        Scene s = Start(V(0f, -20f, 0f), 16384, V(-400f, -400f, 0f));
        PlayerInputFrame lookUp = new() { View = new FRotator(6000, 16384, 0) };
        s.Rig.SetView(6000, 16384);
        Assert.True(s.Run(25f, () => s.Mate.Pawn.bReadyForShortLadder, lookUp), s.Story);
        FVector front = s.Mate.Pawn.Location + (s.Mate.Pawn.Rotation.Vector() * 160f);
        s.Rig.Teleport(V(front.X, front.Y, 0f), 16384);
        s.Run(0.2f, () => false);
        s.Rig.Step(Coop);
        Assert.True(s.Run(12f, () => s.Rig.Controller.IsInState(MovementStateNames.OnLedge)), s.Story);
        Assert.True(s.Run(4f, () => s.Bot.TeamPlay.Goal == TeamGoal.AwaitHoist && !s.Mate.Pawn.bIsCrouched && s.Bots == "s_PlayerWalkingSt0H"), s.Story);
        s.Rig.Step(Coop);
        bool up = s.Run(20f, () => s.Mate.Pawn.Location.Z > 512f && s.Mate.Pawn.Physics == EPhysics.PHYS_Walking);
        output.WriteLine(s.Story);
        Assert.True(up, s.Story);
        s.Run(3f, () => s.Bot.TeamPlay.Goal == TeamGoal.None);
        Assert.Equal(1, s.Bot.TeamPlay.Done[(int)TeamGoal.ClimbHoist]);
    }

    [Fact]
    public void HavingBoostedAPlayerWhoGoesOnUpItLeavesToo()
    {
        Scene s = Start(V(0f, -20f, 0f), 16384, V(-400f, -400f, 0f));
        s.Rig.SetView(6000, 16384);
        Assert.True(s.Run(25f, () => s.Mate.Pawn.bReadyForShortLadder, new() { View = new FRotator(6000, 16384, 0) }), s.Story);
        FVector front = s.Mate.Pawn.Location + (s.Mate.Pawn.Rotation.Vector() * 160f);
        s.Rig.Teleport(V(front.X, front.Y, 0f), 16384);
        s.Run(0.2f, () => false);
        s.Rig.Step(Coop);
        Assert.True(s.Run(12f, () => s.Rig.Controller.IsInState(MovementStateNames.OnLedge)), s.Story);
        Assert.True(s.Run(4f, () => s.Bot.TeamPlay.Goal == TeamGoal.AwaitHoist), s.Story);
        s.Run(1f, () => s.Rig.Pawn.Physics != EPhysics.PHYS_Ledge, Forward);
        Assert.True(s.Run(TeamHoistK.AwaitSeconds, () => s.Bot.TeamPlay.Goal == TeamGoal.None), s.Story);
    }
}
