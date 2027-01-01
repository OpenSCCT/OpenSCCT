using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using K = OpenScct.Game.Combat.K;

namespace OpenScct.Game.SBase;

// Presses made slightly early (OpenSCCT addition, the original drops them). They live only on the machine that holds the
// keys: PlayerMove reads them and is never replayed, and the server sees nothing but the action that follows.
public partial class SPlayerController
{
    private enum EarlyPress
    {
        None,
        Jump,
        Drop,
        Use,
        Fire,
    }

    private EarlyPress _earlyPress;
    private float _earlyHeardAt = float.NegativeInfinity;
    private byte _earlyUsing;
    private float _earlyUseAt;
    private float _grabPressedAt = float.NegativeInfinity;

    // ---- a grab pressed before the merc is in reach ----------------------------------------------------------

    /// <summary>A press that did nothing is kept for a moment. One that did something is over.</summary>
    private void KeepGrabPress(bool didNothing) => _grabPressedAt = didNothing ? Level.TimeSeconds : float.NegativeInfinity;

    private bool GrabPressIsKept => Level.TimeSeconds - _grabPressedAt is > 0f and <= K.GrabPressWindow;

    /// <summary>Tries a kept press again: only the grab, never the revive, elbow or interaction that Use also means.</summary>
    private void RetryGrab(IMovementHooks hooks)
    {
        if (bPressedJump)
        {
            KeepGrabPress(false);
        }
        else if (GrabPressIsKept && SBPawn is { bIsRolling: false } && hooks.UseSearch(this, 0, false))
        {
            KeepGrabPress(false);
        }
    }

    // ---- a press made while a catch clip plays ----------------------------------------------------------------

    private bool HeardJustNow => Level.TimeSeconds - _earlyHeardAt is >= 0f and <= K.EarlyPressGap;

    /// <summary>Every tick of a catch clip. True on the first one, which forgets the presses of the last clip.</summary>
    private bool ListenForEarlyPress()
    {
        bool begins = !HeardJustNow;
        if (begins)
        {
            _earlyPress = EarlyPress.None;
            _earlyUsing = bUsing;
        }

        _earlyHeardAt = Level.TimeSeconds;
        return begins;
    }

    /// <summary>The ledge and pipe catch: the last of jump and crouch counts.</summary>
    private void ListenForClimbPress()
    {
        bool begins = ListenForEarlyPress();
        if (bPressedJump)
        {
            _earlyPress = EarlyPress.Jump;
        }
        else if (bCrouchWithRoll && !begins)
        {
            // On the first tick this is the stance the spy came with.
            _earlyPress = EarlyPress.Drop;
        }

        bPressedJump = false;
        bCrouchWithRoll = false;
    }

    /// <summary>The catch of a merc: a new press of Use counts, not the one that began the grab.</summary>
    private void ListenForFinishPress()
    {
        ListenForEarlyPress();
        if (bUsing == 1 && _earlyUsing != 1)
        {
            _earlyPress = EarlyPress.Use;
            _earlyUseAt = Level.TimeSeconds;
        }

        _earlyUsing = bUsing;
    }

    /// <summary>Fire during the catch of a merc.</summary>
    private void HearEarlyFire()
    {
        if (!bIsInInventoryMode)
        {
            ListenForEarlyPress();
            _earlyPress = EarlyPress.Fire;
        }
    }

    /// <summary>The press kept from the clip that has just ended, once.</summary>
    private EarlyPress TakeEarlyPress()
    {
        EarlyPress press = HeardJustNow ? _earlyPress : EarlyPress.None;
        _earlyPress = EarlyPress.None;
        bool doubleTap = press == EarlyPress.Use && Level.TimeSeconds - _earlyUseAt > K.EarlyNeckBreakWindow;
        return doubleTap ? EarlyPress.None : press;
    }
}
