using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

public sealed partial class DoorAi
{
    private DoorEvents Events => _bot.World.DoorEvents;

    private bool BlocksCrossing(SBasePawn pawn) =>
        _bot.World.Collision.LineCheck(out _, pawn, _crossTo, _crossFrom, default, MoverFlags);

    /// <summary>The longest rest after a press (s) that is waited out in front of the switch.</summary>
    private const int LongestSettling = 15;

    private static readonly Name NameWaitingBefore = new("WaitingBeforeActivation");
    private static readonly Name NameWaitingAfter = new("WaitingBeforeDesactivation");

    /// <summary>After a press that could only put the switch or its alarm back: the next one, from where the bot stands.</summary>
    private bool PressAgain(float now)
    {
        if (!_pressIsIdle || _switch is null || ++_idlePresses >= DoorEvents.MostPresses)
        {
            return false;
        }

        _pressIsIdle = false;
        Enter(Phase.Face, now);
        return true;
    }

    /// <summary>The switch takes no press for a moment after the last one.</summary>
    private static bool Settling(SInterrupteur button) => button.TriggerInteraction is { } entry &&
        (entry.IsInState(NameWaitingBefore) || button.iAttenteAvantDesactivation <= LongestSettling && entry.IsInState(NameWaitingAfter));

    /// <summary>
    /// An accepted press may still be in a switch timer, a delayed relay queue, or mover motion. Read the pending
    /// work instead of guessing a retry delay: pressing Aquarius's button twice schedules two opposite toggles.
    /// Also sees work queued by teammates before this bot arrived.
    /// </summary>
    private bool PendingOpening(Mover door) => door.bInterpolating || door.bDelaying || Events.Pending(door);
}
