using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Movement;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Game.Tests.Movement;
using OpenScct.Physics.Collision;
using Xunit;
using static OpenScct.Game.Tests.AI.AiTestKit;

namespace OpenScct.Game.Tests.AI;

/// <summary>What a bot asks its side for: when, how often, who reads it, and what comes of it (docs/AI.md, "What they ask for").</summary>
public sealed class BotRequestTests(ITestOutputHelper output)
{
    private static readonly AiDifficulty Calm = AiDifficulty.For(AiSkill.Expert) with { DecisionNoise = 0f };

    /// <summary>The rig's own pawn is the bot, held still unless a test lets it play; the mate is a person of its side.</summary>
    private sealed class Scene
    {
        public required PawnRig Rig { get; init; }
        public required RigMate Person { get; init; }
        public required AiWorld World { get; init; }
        public required AiController Bot { get; init; }
        public List<(float At, string Text)> Lines { get; } = [];
        public List<(AiMark Mark, FVector At)> Marks { get; } = [];

        public int Asked(AiRequest kind) => Bot.Requested[(int)kind];

        /// <summary>The bot thinks and talks but does not move.</summary>
        public void Run(float seconds, Action? each = null)
        {
            for (int i = 0; i < seconds * Sim.Hz; i++)
            {
                each?.Invoke();
                Bot.Tick();
                AiInput.Idle.ApplyTo(Bot.Controller);
                Rig.World.Step();
            }
        }
    }

    private static Scene Start(PawnTeam team, FVector bot, FVector person, bool sameSide = true, AiDifficulty? difficulty = null)
    {
        PawnRig rig = Rig(Floor(5000f), null, bot, team);
        RigMate mate = rig.AddMate(sameSide ? team : team == PawnTeam.Spy ? PawnTeam.Merc : PawnTeam.Spy, person, 16384);
        AiWorld world = World(rig, V(-900, -900, -100), V(900, 900, 400));
        int side = team == PawnTeam.Merc ? 1 : 0;
        GiveTeam(rig, rig.Controller, side);
        GiveTeam(rig, mate.Controller, sameSide ? side : 1 - side);
        var scene = new Scene { Rig = rig, Person = mate, World = world, Bot = new AiController(world, rig.Controller, difficulty ?? Calm, 0) };
        world.Said += (_, line) => scene.Lines.Add((world.Now, line));
        world.Marked += (_, mark, at) => scene.Marks.Add((mark, at));
        scene.Run(0.6f);
        return scene;
    }

    private static void GiveTeam(PawnRig rig, SPlayerController pc, int team)
    {
        pc.PlayerReplicationInfo ??= rig.Level.SpawnActor(new PlayerReplicationInfo(), default, default)!;
        pc.PlayerReplicationInfo.Team = rig.Level.SpawnActor(new TeamInfo { TeamIndex = team }, default, default);
    }

    private static SComputerObjectiveTrigger Terminal(PawnRig rig, FVector point, string name) =>
        rig.Level.SpawnActor(new SComputerObjectiveTrigger
        {
            bStatic = false, bNoDelete = false, bCollideActors = false, bBlockPlayers = false,
            UseRelativeLocation = default, bActive = true, TriggerName = name,
        }, point, default)!;

    private static void KnockOut(SBasePawn pawn) => pawn.bSleeping = pawn.bLyingOnGround = true;

    private void Show(Scene s) => output.WriteLine(string.Join("\n", s.Lines) + "\n" + string.Join("\n", s.Marks));

    [Theory]
    [InlineData(PawnTeam.Spy)]
    [InlineData(PawnTeam.Merc)]
    public void ADownedBotCallsOnceAndMarksWhereHeLies(PawnTeam team)
    {
        Scene s = Start(team, V(0, 0, 0), V(0, -800, 0));
        s.Run(10f, () => KnockOut(s.Rig.Pawn));
        Show(s);
        Assert.Equal(1, s.Asked(AiRequest.Down));
        Assert.Single(s.Lines);
        (AiMark mark, FVector at) = Assert.Single(s.Marks);
        Assert.Equal(AiMark.Place, mark);
        Assert.True((at - s.Rig.Pawn.Location).Size() < 50f);
        s.Run(45f, () => KnockOut(s.Rig.Pawn));
        Assert.InRange(s.Asked(AiRequest.Down), 2, 3);
    }

    [Fact]
    public void WithClassicVoiceTheDownedAreSilent()
    {
        Scene s = Start(PawnTeam.Spy, V(0, 0, 0), V(0, -800, 0));
        s.Rig.Controller.GameReplicationInfo = s.Rig.Level.SpawnActor(new GameReplicationInfo { VoiceChatMode = EVoiceChatMode.VCM_Classic }, default, default)!;
        KnockOut(s.Rig.Pawn);
        s.Run(5f);
        Assert.Empty(s.Lines);
        Assert.Equal(0, s.Asked(AiRequest.Down));
    }

    [Fact]
    public void WithNobodyToReadItNothingIsWritten()
    {
        // The only person plays on the other side; a mate without a player stands by.
        Scene s = Start(PawnTeam.Merc, V(0, 0, 0), V(0, -800, 0), sameSide: false);
        s.Rig.AddMate(PawnTeam.Merc, V(300, -800, 0), 0);
        KnockOut(s.Rig.Pawn);
        s.Run(5f);
        Assert.Equal(1, s.Asked(AiRequest.Down));
        Assert.Empty(s.Lines);
        Assert.Empty(s.Marks);
    }

    [Theory]
    [InlineData(PawnTeam.Spy)]
    [InlineData(PawnTeam.Merc)]
    public void ATappedBotWritesForTheEnemyWhoListens(PawnTeam team)
    {
        int listener = team == PawnTeam.Merc ? 0 : 1;
        Scene alone = Hurt(tapped: false), s = Hurt(tapped: true);
        Assert.Empty(alone.Lines);
        Assert.Equal(1, s.Asked(AiRequest.Fire));
        Assert.NotEmpty(s.Lines);
        // The enemy reads the words and gets no mark. The bot asks its side for the same things either way.
        Assert.Empty(s.Marks);
        Assert.Equal(alone.Bot.Requested, s.Bot.Requested);

        // His own side's tag, a listener on the ground and the Team voice mode each close the channel.
        s.Rig.Pawn.iTeamSpying = 1 - listener;
        Assert.False(s.Person.Controller.ReadsHackedComms(s.Rig.Controller));
        s.Rig.Pawn.iTeamSpying = listener;
        KnockOut(s.Person.Pawn);
        Assert.False(s.Person.Controller.ReadsHackedComms(s.Rig.Controller));
        s.Person.Pawn.bLyingOnGround = false;
        Assert.True(s.Person.Controller.ReadsHackedComms(s.Rig.Controller));
        s.Person.Controller.GameReplicationInfo = s.Rig.Level.SpawnActor(new GameReplicationInfo { VoiceChatMode = EVoiceChatMode.VCM_Team }, default, default)!;
        Assert.False(s.Person.Controller.ReadsHackedComms(s.Rig.Controller));

        Scene Hurt(bool tapped)
        {
            // The only person plays on the other side. The bot's mate has no player.
            Scene scene = Start(team, V(0, 0, 0), V(0, -800, 0), sameSide: false);
            scene.Rig.AddMate(team, V(300, -800, 0), 0);
            if (tapped) scene.Rig.Pawn.HitBySpyBullet(listener);
            Assert.Equal(tapped, scene.Person.Controller.ReadsHackedComms(scene.Rig.Controller));
            scene.Run(10f, () => scene.Rig.Pawn.Health = 30);
            Show(scene);
            return scene;
        }
    }

    [Fact]
    public void ABotWithoutTeamworkAsksForNothing()
    {
        Scene s = Start(PawnTeam.Merc, V(0, 0, 0), V(0, -800, 0), difficulty: Calm with { Teamwork = 0f });
        KnockOut(s.Rig.Pawn);
        s.Run(5f);
        Assert.Equal(0, s.Asked(AiRequest.Down));
        Assert.Empty(s.Lines);
    }

    [Fact]
    public void UnderFireAndLosingHeCallsForHelpButNotForAScratch()
    {
        Scene s = Start(PawnTeam.Merc, V(0, 0, 0), V(0, -800, 0));
        int full = SHealMateInteraction.DefaultHealth(s.Rig.Pawn);
        s.Rig.Pawn.Health = full * 8 / 10;
        s.Run(3f);
        Assert.Equal(0, s.Asked(AiRequest.Fire));
        s.Rig.Pawn.Health = full * 4 / 10;
        s.Run(3f);
        Assert.Equal(1, s.Asked(AiRequest.Fire));
        s.Rig.Pawn.Health = full * 3 / 10;
        s.Run(3f);
        Show(s);
        Assert.Equal(1, s.Asked(AiRequest.Fire));
    }

    [Theory]
    [InlineData(PawnTeam.Spy)]
    [InlineData(PawnTeam.Merc)]
    public void HurtHeAsksForHealingOnceAMinuteAndThanksThePersonWhoHealsHim(PawnTeam team)
    {
        Scene s = Start(team, V(0, 0, 0), V(0, 400, 0));
        int full = SHealMateInteraction.DefaultHealth(s.Rig.Pawn);
        s.Person.Controller.iHealShot = 2;
        s.Rig.Pawn.Health = full * 4 / 10;
        s.Run(3f);
        Assert.Equal(0, s.Asked(AiRequest.Heal)); // Not in the middle of the fight.
        s.Run(45f);
        Show(s);
        Assert.Equal(1, s.Asked(AiRequest.Heal));

        // The person steps up to him and heals him, several times over: now and then he says thanks.
        for (int i = 0; i < 6; i++)
        {
            FVector before = s.Rig.Pawn.Location + V(0, 130, 0);
            s.Person.Pawn.SetLocation(before);
            s.Person.Pawn.Rotation = new FRotator(0, -16384, 0);
            s.Person.Controller.SetViewRotation(new FRotator(0, -16384, 0));
            s.Rig.Pawn.Health = full * 4 / 10;
            s.Run(4f);
            s.Rig.Pawn.Health = full;
            s.Run(60f);
        }

        Show(s);
        Assert.InRange(s.Asked(AiRequest.Thanks), 1, 6);
    }

    [Fact]
    public void NobodyWithAShotLeftIsAskedForOne()
    {
        Scene s = Start(PawnTeam.Merc, V(0, 0, 0), V(0, 400, 0));
        s.Person.Controller.iHealShot = 0;
        s.Rig.Pawn.Health = SHealMateInteraction.DefaultHealth(s.Rig.Pawn) * 4 / 10;
        s.Run(12f);
        Assert.Equal(0, s.Asked(AiRequest.Heal));
    }

    [Fact]
    public void AMercTooFarFromAnAttackedTerminalTellsThePerson()
    {
        Scene s = Start(PawnTeam.Merc, V(0, -800, 0), V(0, 800, 0));
        SComputerObjectiveTrigger terminal = Terminal(s.Rig, V(0, 4500, 80), "Vault chamber");
        s.Run(1.5f);
        s.Run(20f, () => terminal.bTriggering = true);
        Show(s);
        Assert.Equal(1, s.Asked(AiRequest.Objective));
        Assert.Contains(s.Lines, l => l.Text.Contains("Vault chamber"));
        Assert.Contains(s.Marks, m => (m.At - terminal.Location).Size() < 1f);
    }

    [Fact]
    public void ASpyAsksForTheGuardOfHisTerminalToBeDrawnOff()
    {
        Scene s = Start(PawnTeam.Spy, V(0, -800, 0), V(-800, -800, 0));
        SComputerObjectiveTrigger terminal = Terminal(s.Rig, V(0, 700, 80), "Vault chamber");
        RigMate guard = s.Rig.AddMate(PawnTeam.Merc, V(0, 900, 0), 16384);
        s.Run(20f, () => s.Bot.Memory.Report(guard.Pawn, guard.Pawn.Location, s.World.Now, 0.8f, AiContactSource.Told));
        Show(s);
        Assert.Equal(1, s.Asked(AiRequest.Guarded));
        Assert.Contains(s.Marks, m => (m.At - terminal.Location).Size() < 1f);
    }

    [Fact]
    public void HeSaysWhatHeGoesForNowAndThen()
    {
        Scene s = Start(PawnTeam.Spy, V(-800, -800, 0), V(800, -800, 0));
        Terminal(s.Rig, V(0, 800, 80), "Vault chamber");
        s.Run(300f);
        Show(s);
        // Once a minute at the most, and not every time.
        Assert.InRange(s.Lines.Count, 1, 5);
        Assert.All(s.Lines, l => Assert.Contains("Vault chamber", l.Text));
    }

    [Fact]
    public void ABotHealsTheMateWhoAskedAndOnlyOneOfThemComes()
    {
        PawnRig rig = Rig(Floor(5000f), null, V(0, 0, 0), PawnTeam.Merc);
        RigMate near = rig.AddMate(PawnTeam.Merc, V(250, 0, 0), 0), far = rig.AddMate(PawnTeam.Merc, V(-850, 0, 0), 0);
        AiWorld world = World(rig, V(-900, -900, -100), V(900, 900, 400));
        near.Controller.iHealShot = far.Controller.iHealShot = 2;
        AiController[] bots = [new(world, rig.Controller, Calm, 0), new(world, near.Controller, Calm, 1), new(world, far.Controller, Calm, 2)];
        foreach (AiController bot in bots) bot.Tick();
        AiController helper = Assert.IsType<AiController>(world.HelperFor(bots[0], rig.Pawn, AiRequest.Heal, rig.Pawn, world.Now));
        Assert.Same(bots[1], helper);
        world.Teams[1].Requests.Add(bots[0], AiRequest.Heal, rig.Pawn, world.Now, said: false).TakeBy(helper, world.Now);
        Assert.True(world.Teams[1].Requests.TakenByOther(AiRequest.Heal, rig.Pawn, bots[2], world.Now));
        Assert.False(world.Teams[1].Requests.TakenByOther(AiRequest.Heal, rig.Pawn, bots[1], world.Now));
        rig.Pawn.Health = SHealMateInteraction.DefaultHealth(rig.Pawn) * 4 / 10;
        bool came = false;
        for (int i = 0; i < 10 * Sim.Hz; i++)
        {
            foreach (AiController bot in bots) { bot.Tick(); AiInput.Idle.ApplyTo(bot.Controller); }
            rig.World.Step();
            came |= bots[1].TeamPlay.Goal == TeamGoal.Heal;
            Assert.NotEqual(TeamGoal.Heal, bots[2].TeamPlay.Goal);
        }

        Assert.True(came, bots[1].Status);
    }

    [Fact]
    public void HeAsksThePersonWhoCarriesHisSparesForARefill()
    {
        Scene s = Start(PawnTeam.Merc, V(0, 0, 0), V(0, 400, 0));
        var frag = s.Rig.Level.SpawnActor(new SGadFragGrenade { Charge = 0 }, default, default)!;
        s.Rig.Pawn.MyGadget = frag;
        s.Run(10f);
        Assert.Equal(0, s.Asked(AiRequest.Refill));
        s.Person.Pawn.aBackPackOwner_A = s.Rig.Pawn;
        s.Person.Pawn.aNbChargesGad_Mate_A0 = 1;
        s.Run(30f);
        Show(s);
        Assert.Equal(1, s.Asked(AiRequest.Refill));
        Assert.Single(s.Lines);
    }

    /// <summary>A spy holds one merc bot. The other goes to look and says so once.</summary>
    [Fact]
    public void AGrabbedMercCallsAndTheFreeOneAnswers()
    {
        PawnRig rig = Rig(Floor(5000f), null, V(0, 0, 0), PawnTeam.Merc);
        RigMate free = rig.AddMate(PawnTeam.Merc, V(800, 0, 0), 0), person = rig.AddMate(PawnTeam.Merc, V(0, -4000, 0), 0);
        AiWorld world = World(rig, V(-900, -900, -100), V(900, 900, 400));
        foreach (SPlayerController pc in (SPlayerController[])[rig.Controller, free.Controller, person.Controller]) GiveTeam(rig, pc, 1);
        AiController[] bots = [new(world, rig.Controller, Calm, 0), new(world, free.Controller, Calm, 1)];
        var lines = new List<(AiController Bot, string Text)>();
        world.Said += (bot, line) => lines.Add((bot, line));
        Think(1f, held: false);
        Think(4f, held: true);
        output.WriteLine(string.Join("\n", lines.Select(l => $"{l.Bot.Index} {l.Text}")) + "\n" + rig.Controller.GetStateName() + " " + bots[1].Status);
        Assert.Equal(1, bots[0].Requested[(int)AiRequest.Grabbed]);
        Assert.Equal(1, bots[1].Requested[(int)AiRequest.Answer]);
        Assert.Equal([bots[0], bots[1]], lines.Select(l => l.Bot));

        void Think(float seconds, bool held)
        {
            for (int i = 0; i < seconds * Sim.Hz; i++)
            {
                // Nobody really holds him, so the state would end by itself.
                if (held && !rig.Controller.IsInState(new Name("s_GrabbedByPlayer"))) rig.Controller.GotoState(new Name("s_GrabbedByPlayer"));
                foreach (AiController bot in bots) { bot.Tick(); AiInput.Idle.ApplyTo(bot.Controller); }
                rig.World.Step();
            }
        }
    }

    [Fact]
    public void ALineWithoutAPlaceLeavesNoGap()
    {
        Assert.Equal("I'm down near Vault chamber. Get me up!", AiLines.Fill("I'm down {0}. Get me up!", "near Vault chamber", null));
        Assert.Equal("I'm down. Get me up!", AiLines.Fill("I'm down {0}. Get me up!", null, null));
        Assert.Equal("The terminal is guarded.", AiLines.Fill("{1} is guarded.", null, "the terminal"));
        foreach (AiRequest kind in Enum.GetValues<AiRequest>())
            foreach (bool spy in (bool[])[true, false])
                foreach (string line in AiLines.For(kind, spy, named: true).Concat(AiLines.For(kind, spy, named: false)))
                    Assert.DoesNotContain("{", AiLines.Fill(line, null, null));
    }

    // ---- the climb for two --------------------------------------------------------------------------------------------

    /// <summary>
    /// A terminal on a platform only a boost reaches. The bot asks for one and waits; the person comes, crouches at the wall
    /// with the co-op key, and the bot takes the move.
    /// </summary>
    [Fact]
    public void ASpyAsksForABoostAndTakesItWhenAPersonOffersIt()
    {
        (PawnRig rig, RigMate mate, AiController bot, AiWorld world, List<string> lines, List<(AiMark, FVector)> marks) = Platform();
        bool waiting = Drive(rig, mate, bot, 30f, () => bot.TeamPlay.BoostWantedAt is not null);
        output.WriteLine($"{bot.TeamPlay.Status} {bot.Status} at {mate.Pawn.Location}\n" + string.Join("\n", lines));
        Assert.True(waiting, bot.Status);
        (AiMark mark, FVector at) = Assert.Single(marks);
        Assert.Equal(AiMark.Boost, mark);
        Assert.Equal(at, bot.TeamPlay.BoostWantedAt);
        Assert.Single(lines);

        // He walks up to the wall beside the mark and presses the co-op key there.
        rig.Pawn.SetLocation(V(at.X, 55f, 89.5f));
        rig.Hold(default, 30);
        rig.Step(new PlayerInputFrame { CoopMove = true });
        Assert.True(Drive(rig, mate, bot, 5f, () => rig.Pawn.bReadyForShortLadder), rig.Controller.GetStateName().ToString());
        bool boosted = Drive(rig, mate, bot, 20f, () => mate.Controller.IsInState(MovementStateNames.s_ShortLadder_S_Jump));
        Assert.True(boosted, $"{bot.TeamPlay.Status} {mate.Controller.GetStateName()} at {mate.Pawn.Location}");
    }

    [Fact]
    public void WithNobodyComingHeGoesOnAndLetsThePlaceRest()
    {
        (PawnRig rig, RigMate mate, AiController bot, AiWorld world, List<string> lines, _) = Platform();
        Assert.True(Drive(rig, mate, bot, 30f, () => bot.TeamPlay.BoostWantedAt is not null), bot.Status);
        float since = world.Now;
        Assert.True(Drive(rig, mate, bot, 40f, () => bot.TeamPlay.Goal == TeamGoal.None), bot.TeamPlay.Status);
        Assert.InRange(world.Now - since, AiRequestK.BoostWaitSeconds - 1f, AiRequestK.BoostWaitSeconds + AiRequestK.BoostWaitTeamwork + 1f);
        bool again = Drive(rig, mate, bot, 24f, () => bot.TeamPlay.Goal == TeamGoal.AskBoost);
        output.WriteLine($"{world.Now} {bot.TeamPlay.Status} {bot.TeamPlay.BoostWantedAt}\n" + string.Join("\n", lines));
        Assert.False(again);
        Drive(rig, mate, bot, 60f, () => false);
        output.WriteLine(string.Join("\n", lines));
        Assert.InRange(lines.Count, 1, 2);
    }

    /// <summary>He comes and only stands there: the bot crouches for him instead.</summary>
    [Fact]
    public void APersonWhoOnlyStandsThereIsBoostedHimself()
    {
        (PawnRig rig, RigMate mate, AiController bot, _, List<string> lines, List<(AiMark, FVector At)> marks) = Platform();
        Assert.True(Drive(rig, mate, bot, 30f, () => bot.TeamPlay.BoostWantedAt is not null), bot.Status);
        rig.Pawn.SetLocation(V(marks[0].At.X + 150f, -120f, 89.5f));
        rig.Hold(default, 10);
        bool ready = Drive(rig, mate, bot, 20f, () => mate.Pawn.bReadyForShortLadder);
        output.WriteLine(string.Join("\n", lines));
        Assert.True(ready, $"{bot.TeamPlay.Status} {mate.Controller.GetStateName()} at {mate.Pawn.Location}");
        Assert.Equal(2, lines.Count);
    }

    private static (PawnRig, RigMate, AiController, AiWorld, List<string>, List<(AiMark, FVector)>) Platform()
    {
        CollisionDataBuilder level = Floor();
        level.AddBox(V(-500f, 100f, 0f), V(500f, 700f, 512f));
        TraversalDoc ges = Doc(Ge(0, GEKind.LG, V(-500f, 100f, 512f), V(500f, 100f, 512f)));
        PawnRig rig = Rig(level, ges, V(-1000f, -1000f, 0f));
        OpenScct.Game.Equipment.CombatEquipment.Install(rig.Level);
        RigMate mate = rig.AddMate(PawnTeam.Spy, V(300f, -700f, 0f), 16384);
        InteractionMenuRules.EnsureManager(rig.Controller);
        InteractionMenuRules.EnsureManager(mate.Controller);
        AiWorld world = World(rig, V(-1500f, -1500f, -100f), V(1500f, 1500f, 800f), ges);
        GiveTeam(rig, rig.Controller, 0);
        GiveTeam(rig, mate.Controller, 0);
        Terminal(rig, V(0f, 500f, 592f), "Vault chamber");
        var bot = new AiController(world, mate.Controller, Calm, 0);
        var lines = new List<string>();
        var marks = new List<(AiMark, FVector)>();
        world.Said += (_, line) => lines.Add($"{world.Now:F1} {line}");
        world.Marked += (_, mark, at) => marks.Add((mark, at));
        return (rig, mate, bot, world, lines, marks);
    }

    private static bool Drive(PawnRig rig, RigMate mate, AiController bot, float seconds, Func<bool> done)
    {
        for (int i = 0; i < seconds * Sim.Hz; i++)
        {
            bot.Tick();
            AiInput a = bot.LastInput;
            mate.Input = new PlayerInputFrame
            {
                BT_Up = a.BT_Up, BT_Down = a.BT_Down, BT_Left = a.BT_Left, BT_Right = a.BT_Right, bCrouch = a.bCrouch, bRoll = a.bRoll,
                bUsing = a.bUsing, bFireMode = a.bFireMode, bUseBackToWall = a.bUseBackToWall, View = a.View, FastSpeed = a.FastSpeed,
            };
            rig.Step(default);
            if (done()) return true;
        }

        return false;
    }
}
