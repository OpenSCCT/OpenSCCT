using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.Objectives;

// spec/game/lobby-and-match-creation.md "Alternate Mode": the host's additional hacking time.
public sealed class ExtraHackTimeTests
{
    private static void Host(ObjWorld w, bool alternate, byte seconds)
    {
        USPersistentData pd = USPersistentData.CreateInitialized();
        pd.bAlternateMode = alternate;
        pd.ExtraHackSeconds = seconds;
        w.Level.Info!.Game = new SGameInfo { PersistentData = pd };
    }

    [Theory]
    [InlineData(true, 5, 15)]
    [InlineData(true, 0, 10)]
    [InlineData(false, 5, 10)] // only Alternate Mode uses it
    [InlineData(true, 200, 40)] // never more than the page offers
    public void A_terminal_takes_the_extra_seconds_once_however_often_it_resets(bool alternate, byte extra, int expected)
    {
        var w = new ObjWorld();
        SComputerObjectiveTrigger? terminal = null;
        w.Load(x => terminal = x.Place(new SComputerObjectiveTrigger { DominationCaptureTime = 10 }, default));
        Host(w, alternate, extra);

        terminal!.Reset();
        terminal.Reset();

        Assert.Equal(expected, terminal.DominationCaptureTime);
        Assert.Equal(expected, terminal.CaptureTime);
        terminal.DeltaCaptureTime = expected / 2f;
        Assert.Equal(50, terminal.GetHackPercent());
    }

    [Theory]
    [InlineData(4, true, 5, 9)]
    [InlineData(4, true, 0, 4)]
    [InlineData(4, false, 5, 4)]
    [InlineData(0, true, 5, 0)] // a plain switch stays a plain switch
    public void A_panel_takes_the_extra_seconds(int authored, bool alternate, byte extra, int expected)
    {
        var w = new ObjWorld();
        SInterrupteur? panel = null;
        w.Load(x => panel = x.Place(new SInterrupteur { iHackingTime = authored }, default));
        Host(w, alternate, extra);
        Assert.Equal(expected, SwitchHackRules.HackSeconds(panel!));
    }

    [Fact]
    public void The_server_refuses_a_panel_hack_that_ends_before_the_extra_time()
    {
        var w = new ObjWorld();
        SInterrupteur? panel = null;
        w.Load(x => panel = x.Place(new SInterrupteur
        {
            iHackingTime = 2, fInteractionRadius = 80f, fInteractionHeight = 100f, bInteractInFront = false,
            UsableBy = Usable.U_SPAWNOFFENSE, Event = "panel",
        }, default));
        Host(w, true, 3);
        TestPC pc = w.AddPlayer(true, new FVector(40f, 0f, 0f));
        STriggerInteraction entry = panel!.TriggerInteraction!;
        ObjWorld.Touch(pc, panel.InteractionObj!);
        EventCounter target = w.Level.Spawn<EventCounter>(tag: "panel")!;
        InteractionMenuRules.InteractionInit(pc, entry, 0);
        InteractionMenuRules.Interaction(pc, entry, K.SubStart);
        pc.GotoState("s_Hack_Use");
        pc.SetTimer(0f, false);
        w.Run(2.5f);
        InteractionMenuRules.InteractionPost(pc, entry, K.SubSuccess);
        Assert.Equal(0, target.Triggers);
        w.Run(2.7f);
        InteractionMenuRules.InteractionPost(pc, entry, K.SubSuccess);
        Assert.Equal(1, target.Triggers);
    }
}
