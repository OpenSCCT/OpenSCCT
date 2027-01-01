using OpenScct.Core;
using OpenScct.Game.SBase;

namespace OpenScct.TestBots;

/// <summary>One frame of a bot's input. <see cref="ApplyTo"/> writes it before the client's world ticks.</summary>
public struct BotInput
{
    public byte BT_Up;
    public byte BT_Down;
    public byte BT_Left;
    public byte BT_Right;

    /// <summary>The crouch button. It toggles, so hold it for one frame and release it in the next.</summary>
    public byte bCrouch;

    /// <summary>The Use button. Holding opens the Use menu and releasing acts on its entry.</summary>
    public byte bUsing;

    /// <summary>Holds the fire button (bFire). <see cref="FirePressed"/> also calls the Fire exec.</summary>
    public bool FireHeld;

    public bool FirePressed;

    public bool FastSpeed;

    /// <summary>The view (controller rotation) for this frame, or null. A merc's aim turns with it.</summary>
    public FRotator? View;

    /// <summary>The desired rotation for this frame, or null. The rifle fires along it.</summary>
    public FRotator? Aim;

    public static BotInput Idle => default;

    /// <summary>Writes the input on <paramref name="pc"/>.</summary>
    public readonly void ApplyTo(SPlayerController pc)
    {
        pc.BT_Up = BT_Up;
        pc.BT_Down = BT_Down;
        pc.BT_Left = BT_Left;
        pc.BT_Right = BT_Right;
        pc.bCrouch = bCrouch;
        pc.bUsing = bUsing;
        pc.bFastSpeed = FastSpeed;
        pc.aTurn = 0f;
        pc.aLookUp = 0f;
        if (View is { } view)
        {
            // A merc's view follows the aim every frame (UpdateRotationAttaquant_Mouse), so a turn written to Rotation
            // alone is undone before the move. SetViewRotation turns the aim too.
            pc.SetViewRotation(view);
        }

        if (Aim is { } aim)
        {
            pc.MyDesiredRotation = aim;
            pc.LocalMyDesiredRotation = aim;
        }

        pc.bFire = (byte)(FireHeld ? 1 : 0);
        if (FirePressed)
        {
            pc.eventFire(1f);
        }
    }
}
