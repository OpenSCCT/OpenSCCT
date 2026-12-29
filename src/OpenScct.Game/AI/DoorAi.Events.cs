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
    /// Another of the side is about to open this door, at a switch near him: whoever comes after him waits at the door.
    /// </summary>
    private bool MateOpens(SBasePawn pawn, Mover door)
    {
        foreach (AiController mate in _bot.World.Bots)
        {
            if (ReferenceEquals(mate, _bot) || mate.Brain?.Doors is not { } his || his._spy != _spy || !ReferenceEquals(his._door, door) ||
                his._phase is not (Phase.Walk or Phase.Face or Phase.Press or Phase.Menu or Phase.Hack or Phase.Wait) ||
                mate.Pawn is not { Health: > 0 } other || (other.Location - pawn.Location).SizeSquared() > QueueRange * QueueRange) continue;
            return true;
        }

        // A person of the team at the switch.
        foreach (SInterrupteur button in Events.Switches)
        {
            if (button.TriggerInteraction is { bInUse: true } && (button.Location - pawn.Location).SizeSquared() < QueueRange * QueueRange &&
                Events.SwitchReachesDoor(button, door)) return true;
        }

        return false;
    }

    /// <summary>How far off the mate may be (uu), and the longest wait for him (s).</summary>
    private const float QueueRange = 1200f, QueueSeconds = 14f;

    /// <summary>
    /// An accepted press may still be in a switch timer, a delayed relay queue, or mover motion. Read the pending
    /// work instead of guessing a retry delay: pressing Aquarius's button twice schedules two opposite toggles.
    /// Also sees work queued by teammates before this bot arrived.
    /// </summary>
    private bool PendingOpening(Mover door) => door.bInterpolating || door.bDelaying || Events.Pending(door);
}
