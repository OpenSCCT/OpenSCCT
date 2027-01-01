using System;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Merc bots answer the map's alarms from what their HUD shows (docs/AI.md, "Alarms").</summary>
public sealed class MercAlarmTests
{
    /// <summary>An alarm and a device that marks itself on the HUD, <paramref name="far"/> uu or more from the first merc.</summary>
    private static (SAlarm Alarm, SBasicGamePlayObject Beam) Place(BotScene scene, float far, bool marked = true)
    {
        NavGraph graph = scene.World.MercNav;
        FVector from = scene.Merc.Pawn!.Location;
        var costs = new float[graph.NodeCount];
        graph.CostsFrom(graph.NearestNode(from, scene.Merc.Pawn.CollisionHeight), costs.AsSpan());
        int at = Enumerable.Range(0, graph.NodeCount).First(n => graph.Node(n).Standing && costs[n] > far && float.IsFinite(costs[n]) && (graph.Node(n).Floor - from).Size() > far);
        var beam = scene.World.Level.SpawnActor(new SCamera { bStatic = false, bNoDelete = false }, graph.Node(at).Floor + new FVector(0f, 0f, 60f), default)!;
        beam.iPriority = marked ? 5 : 0;
        var alarm = scene.World.Level.SpawnActor(new SAlarm { bStatic = false, bNoDelete = false, Duration = 60 }, default, default)!;
        // Nobody to find: what is tested is the answer, not a fight on the way.
        scene.Spy.Pawn!.Destroy();
        scene.Step(AlarmK.GatherSeconds + 0.1f);
        return (alarm, beam);
    }

    private static bool Answers(AiController bot) => bot.Brain is MercAi { Goal: MercAi.GAlarm };

    [Fact]
    public void AMercRunsToTheMarkedDeviceAndSearchesThere()
    {
        using BotScene scene = BotScene.Start();
        (SAlarm alarm, SBasicGamePlayObject beam) = Place(scene, 900f);
        scene.Release(scene.Merc);
        scene.Step(1f);
        Assert.False(Answers(scene.Merc));
        alarm.eventTrigger(beam, null);
        Assert.True(scene.Until(() => Answers(scene.Merc), 3f), "He never set off.");
        float nearest = float.MaxValue;
        Assert.True(scene.Until(() =>
        {
            nearest = SvmMath.Min(nearest, (scene.Merc.Pawn!.Location - beam.Location).Size());
            return scene.MercBrain.AlarmsSearched > 0;
        }, 60f), $"He never finished the search; nearest {nearest:F0}, {scene.Merc.Status}");
        Assert.True(nearest < 350f, $"nearest {nearest:F0}");
    }

    [Fact]
    public void AnAlarmThatMarksNothingAndOneThatStandsDownSendNobody()
    {
        using BotScene scene = BotScene.Start();
        (SAlarm alarm, SBasicGamePlayObject beam) = Place(scene, 900f, marked: false);
        scene.Release(scene.Merc);
        alarm.eventTrigger(beam, null);
        Assert.False(scene.Until(() => Answers(scene.Merc), 4f));
        alarm.eventUnTrigger(beam, null);
        Assert.False(scene.Until(() => Answers(scene.Merc), 2f));
    }

    [Fact]
    public void OneOfTwoGoesAndTheOtherHolds()
    {
        using BotScene scene = BotScene.Start(mercs: 2);
        (SAlarm alarm, SBasicGamePlayObject beam) = Place(scene, 700f);
        scene.Release([.. scene.Mercs]);
        scene.Step(1f);
        alarm.eventTrigger(beam, null);
        Assert.True(scene.Until(() => scene.Mercs.Any(Answers), 3f));
        bool both = scene.Until(() => scene.Mercs.All(Answers), 8f);
        Assert.False(both);
    }

    [Fact]
    public void TheSameBeamTrippedAgainAndAgainDrawsHimOffLessEachTime()
    {
        using BotScene scene = BotScene.Start();
        (SAlarm alarm, SBasicGamePlayObject beam) = Place(scene, 600f);
        scene.Release(scene.Merc);
        alarm.eventTrigger(beam, null);
        Assert.True(scene.Until(() => scene.MercBrain.AlarmsSearched > 0, 60f));
        AiWorld.AlarmCall call = Assert.Single(scene.World.AlarmCalls);
        Assert.Equal(1, call.Vain);
        // Tripped again at once: he has just been there.
        scene.Step(1.5f);
        alarm.eventTrigger(beam, null);
        Assert.False(scene.Until(() => Answers(scene.Merc), 5f));
        // Again a good while later: he looks once more.
        scene.Step(AlarmK.QuietSeconds);
        alarm.eventTrigger(beam, null);
        Assert.True(scene.Until(() => Answers(scene.Merc), 5f));
    }

    [Fact]
    public void AnAlarmTakesAMercOffHisMines()
    {
        using BotScene scene = BotScene.Start();
        (SAlarm alarm, SBasicGamePlayObject beam) = Place(scene, 900f);
        scene.Release(scene.Merc);
        Assert.True(scene.Until(() => scene.MercBrain.Goal == MercAi.GGuard, 5f));
        alarm.eventTrigger(beam, null);
        Assert.True(scene.Until(() => Answers(scene.Merc), 2f), scene.Merc.Status);
    }

    [Fact]
    public void TeamworkBelowNormalSharesTheWorkOutNowAndThen()
    {
        using BotScene scene = BotScene.Start();
        float Alone(int? trait, AiSkill skill)
        {
            scene.Merc.Difficulty = AiDifficulty.For(skill).With(AiTraits.None.With(AiTrait.Teamwork, trait));
            int alone = 0;
            for (int i = 0; i < 400; i++)
                if (scene.Merc.PlaysAlone(1000f + (i * (AiK.AloneSeconds + 1f)))) alone++;
            return alone / 400f;
        }

        Assert.Equal(1f, Alone(null, AiSkill.Easy));
        Assert.Equal(0f, Alone(null, AiSkill.Normal));
        Assert.Equal(1f, Alone(0, AiSkill.Hard));
        Assert.InRange(Alone(35, AiSkill.Hard), 0.45f, 0.75f);
        Assert.Equal(0f, Alone(50, AiSkill.Hard));
    }

    /// <summary>River Mall counts who is where with nameless alarms on hidden sensors outside the map: no marker, nobody goes.</summary>
    [Theory]
    [InlineData("", 0, true, false)]
    [InlineData("Lobby", 0, true, true)]
    [InlineData("", 0, false, true)]
    public void AHiddenSensorOfANamelessAlarmIsNoMarker(string name, int priority, bool hidden, bool marks)
    {
        using BotScene scene = BotScene.Start();
        Level level = scene.World.Level;
        var sensor = level.SpawnActor(new SVolumetricSensor { bStatic = false, bNoDelete = false }, new FVector(0f, 0f, 9000f), default)!;
        sensor.bHidden = hidden;
        var alarm = level.SpawnActor(new SAlarm { bStatic = false, bNoDelete = false, Duration = 60 }, default, default)!;
        alarm.AlarmName = name;
        alarm.MessagePriority = (byte)priority;
        alarm.MarkTriggerActor(sensor);
        Assert.Equal(marks, ReferenceEquals(alarm.TriggerActor, sensor));
    }

    [Fact]
    public void AMercSearchesRoundATerminalThatHasJustBeenTaken()
    {
        using BotScene scene = BotScene.Start();
        scene.Spy.Pawn!.Destroy();
        SComputerObjectiveTrigger terminal = scene.World.Terminals.First(t => !scene.World.IsTaken(t));
        scene.Step(0.2f);
        terminal.bTriggering = true;
        scene.Step(0.2f);
        Assert.DoesNotContain(scene.World.AlarmCalls, c => ReferenceEquals(c.Source, terminal));
        terminal.bTriggering = false;
        terminal.SkinState = SComputerObjectiveTrigger.SKIN_Hacked;
        scene.Step(0.2f);
        Assert.Contains(scene.World.AlarmCalls, c => ReferenceEquals(c.Source, terminal) && c.Open);
        scene.Release(scene.Merc);
        Assert.True(scene.Until(() => Answers(scene.Merc), 4f), scene.Merc.Status);
    }

    /// <summary>A hack nearly through goes before a spy far from the terminal, for a merc whose mind is on the objectives.</summary>
    [Theory]
    [InlineData(50, false)]
    [InlineData(95, true)]
    public void ANearlyFinishedHackComesBeforeASpyInSight(int percent, bool goes)
    {
        using BotScene scene = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert) with { Traits = AiTraits.None.With(AiTrait.Objective, 100) });
        Assert.True(scene.Pair(350f, 700f, 1));
        scene.Release(scene.Merc);
        Assert.True(scene.Until(() => scene.MercBrain.Goal == MercAi.GEngage, 4f), scene.Merc.Status);
        SComputerObjectiveTrigger terminal = scene.World.Terminals.Where(t => !scene.World.IsTaken(t))
            .OrderByDescending(t => (t.Location - scene.Spy.Pawn!.Location).Size()).First();
        terminal.DominationCaptureTime = 400;
        terminal.CaptureTime = 400 - percent * 4;
        terminal.bTriggering = true;
        Assert.InRange(terminal.GetHackPercent(), percent - 1, percent + 1);
        bool went = scene.Until(() => scene.MercBrain.Goal == MercAi.GRespond, 1.5f);
        Assert.True(goes == went, $"{scene.Merc.Status}; {string.Join(" / ", scene.Merc.Events.Since(0))}");
    }
}
