using OpenScct.Content.Collision;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Movement;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Game.Tests.AI;
using OpenScct.Physics.Collision;
using Xunit;
using static OpenScct.Game.Tests.AI.AiTestKit;

namespace OpenScct.Game.Tests.Team;

/// <summary>Whether, how far and how soon a bot helps a mate, and what comes before it.</summary>
public sealed class TeamWillTests(ITestOutputHelper output)
{
    /// <summary>A bot at the origin and a hurt person of its side at <paramref name="mateAt"/>, on an open floor.</summary>
    private static (PawnRig Rig, RigMate Mate, AiWorld World, AiController Bot) Hurt(PawnTeam team, FVector mateAt, float share,
        AiStyle style = AiStyle.Patient, AiSkill skill = AiSkill.Normal)
    {
        PawnRig rig = Rig(Floor(), null, V(0, 0, 0), team);
        OpenScct.Game.Equipment.CombatEquipment.Install(rig.Level);
        RigMate mate = rig.AddMate(team, mateAt, 0);
        InteractionMenuRules.EnsureManager(rig.Controller);
        InteractionMenuRules.EnsureManager(mate.Controller);
        AiWorld world = World(rig, V(-2400, -900, -100), V(2400, 900, 300));
        rig.WaitStill(30);
        mate.Pawn.Health = (int)(SHealMateInteraction.DefaultHealth(mate.Pawn) * share);
        return (rig, mate, world, new AiController(world, rig.Controller, AiDifficulty.For(skill), 0, style));
    }

    /// <summary>Seconds until the bot sets out to heal, or null.</summary>
    private static float? SetsOut(PawnRig rig, AiController bot, float seconds)
    {
        float from = bot.World.Now;
        for (int i = 0; i < seconds * Sim.Hz; i++)
        {
            bot.Tick();
            if (bot.TeamPlay.Goal == TeamGoal.Heal) return bot.World.Now - from;
            rig.World.Step();
        }

        return null;
    }

    [Theory]
    [InlineData(PawnTeam.Spy)]
    [InlineData(PawnTeam.Merc)]
    public void ASupportBotHelpsSoonerAndFartherThanAnAggressiveOne(PawnTeam team)
    {
        var near = Hurt(team, V(900, 0, 0), 0.4f, AiStyle.Support);
        var nearOther = Hurt(team, V(900, 0, 0), 0.4f, AiStyle.Aggressive);
        float? support = SetsOut(near.Rig, near.Bot, 6f), aggressive = SetsOut(nearOther.Rig, nearOther.Bot, 6f);
        output.WriteLine($"near: support {support}, aggressive {aggressive}; teamwork {near.Bot.Teamwork} and {nearOther.Bot.Teamwork}");
        Assert.NotNull(support);
        Assert.NotNull(aggressive);
        Assert.True(support + 0.25f < aggressive, $"{support} against {aggressive}");

        var far = Hurt(team, V(1750, 0, 0), 0.4f, AiStyle.Support);
        var farOther = Hurt(team, V(1750, 0, 0), 0.4f, AiStyle.Aggressive);
        Assert.NotNull(SetsOut(far.Rig, far.Bot, 6f));
        Assert.Null(SetsOut(farOther.Rig, farOther.Bot, 6f));

        // A scratch: worth the walk to the one, not to the other.
        var scratch = Hurt(team, V(500, 0, 0), 0.68f, AiStyle.Support);
        var scratchOther = Hurt(team, V(500, 0, 0), 0.68f, AiStyle.Aggressive);
        Assert.NotNull(SetsOut(scratch.Rig, scratch.Bot, 6f));
        Assert.Null(SetsOut(scratchOther.Rig, scratchOther.Bot, 6f));
    }

    [Fact]
    public void AnEasyBotStillHelpsAMateNearby()
    {
        var s = Hurt(PawnTeam.Merc, V(500, 0, 0), 0.3f, AiStyle.Patient, AiSkill.Easy);
        Assert.NotNull(SetsOut(s.Rig, s.Bot, 8f));
    }

    [Fact]
    public void AnAlarmCallsAMercOffHisWayToHeal()
    {
        var s = Hurt(PawnTeam.Merc, V(1200, 0, 0), 0.4f, AiStyle.Support, AiSkill.Hard);
        SComputerObjectiveTrigger terminal = s.Rig.Level.SpawnActor(new SComputerObjectiveTrigger
        {
            bStatic = false, bNoDelete = false, bCollideActors = false, bBlockPlayers = false, UseRelativeLocation = default, bActive = true,
        }, V(-1500, 0, 80), default)!;
        Assert.NotNull(SetsOut(s.Rig, s.Bot, 6f));
        bool responds = false;
        for (int i = 0; i < 3 * Sim.Hz && !responds; i++)
        {
            terminal.bTriggering = true;
            s.Bot.Tick();
            s.Rig.World.Step();
            responds = s.Bot.TeamPlay.Goal == TeamGoal.None && s.Bot.Brain is MercAi { Goal: MercAi.GRespond };
        }

        Assert.True(responds, s.Bot.Status);
        for (int i = 0; i < 3 * Sim.Hz; i++)
        {
            terminal.bTriggering = true;
            s.Bot.Tick();
            Assert.Equal(TeamGoal.None, s.Bot.TeamPlay.Goal);
            s.Rig.World.Step();
        }
    }

    [Fact]
    public void AMercOpensTheDoorOnHisWayToAHurtMate()
    {
        CollisionDataBuilder level = Floor();
        level.AddBoxHullCollider(ColliderKind.Mover, "Door", CollisionDataBuilder.WorldFlags, V(-300f, -8f, 0f), V(300f, 8f, 256f));
        PawnRig rig = Rig(level, null, V(0f, -160f, 0f), PawnTeam.Merc);
        OpenScct.Game.Equipment.CombatEquipment.Install(rig.Level);
        var mover = new Mover { bStatic = false, bNoDelete = false, InitialState = "TriggerToggle", Tag = "WardDoor", MoveTime = 1f };
        mover.KeyPos[1] = V(0f, 0f, 320f);
        Mover door = rig.Level.SpawnActor(mover, default, default)!;
        rig.Level.SpawnActor(new SInterrupteur
        {
            bStatic = false, bNoDelete = false, Event = door.Tag, UsableBy = Usable.U_BOTH, UseRelativeLocation = V(40f, 0f, 0f),
            fInteractionRadius = 60f, fInteractionHeight = 120f, bInteractInFront = true,
        }, V(0f, -220f, 0f), new FRotator(0, 16384, 0));
        rig.Collision!.BindLevel(rig.Level, id => id == "Door" ? door : null);
        RigMate mate = rig.AddMate(PawnTeam.Merc, V(0f, 330f, 0f), 16384);
        InteractionMenuRules.EnsureManager(rig.Controller);
        InteractionMenuRules.EnsureManager(mate.Controller);
        // The hall is as wide as the door: there is no way round.
        AiWorld world = World(rig, V(-256f, -320f, -100f), V(256f, 640f, 400f));
        int full = SHealMateInteraction.DefaultHealth(mate.Pawn);
        mate.Pawn.Health = full * 2 / 5;
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Expert), 0, AiStyle.Support);
        bool healed = false;
        string last = string.Empty;
        for (int i = 0; i < 24 * Sim.Hz && !healed; i++)
        {
            bot.Tick();
            rig.World.Step();
            healed = mate.Pawn.Health >= full;
            if (i % 30 == 0 && bot.Status != last) output.WriteLine($"{world.Now:F1} {last = bot.Status} {rig.Pawn.Location} door {door.KeyNum}");
        }

        Assert.True(healed, bot.Status);
        Assert.Equal(1, bot.TeamPlay.Done[(int)TeamGoal.Heal] + (bot.TeamPlay.Goal == TeamGoal.Heal ? 1 : 0));
    }
}
