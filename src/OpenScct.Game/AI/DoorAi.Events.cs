using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

public sealed partial class DoorAi
{
    private DoorEvents Events => _bot.World.DoorEvents;

    private bool BlocksCrossing(SBasePawn pawn) =>
        _bot.World.Collision.LineCheck(out _, pawn, _crossTo, _crossFrom, default, MoverFlags);

    /// <summary>Longest pause after a press that is waited out at the switch (s).</summary>
    private const int LongestSettling = 15;

    private static readonly Name NameWaitingBefore = new("WaitingBeforeActivation");
    private static readonly Name NameWaitingAfter = new("WaitingBeforeDesactivation");

    /// <summary>Presses again, when the last press could only reset the switch or its alarm.</summary>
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

    /// <summary>True while the switch rejects presses shortly after the last one.</summary>
    private static bool Settling(SInterrupteur button) => button.TriggerInteraction is { } entry &&
        (entry.IsInState(NameWaitingBefore) || button.iAttenteAvantDesactivation <= LongestSettling && entry.IsInState(NameWaitingAfter));

    /// <summary>True when a teammate is about to open this door at a nearby switch.</summary>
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

    /// <summary>How far away that teammate may be (uu), and the longest wait (s).</summary>
    private const float QueueRange = 1200f, QueueSeconds = 14f;

    /// <summary>True while an earlier press still works. Another could undo it, because some buttons toggle.</summary>
    private bool PendingOpening(Mover door) => door.bInterpolating || door.bDelaying || Events.Pending(door);
}
