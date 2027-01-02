using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Game.Training;

namespace OpenScct.Game.AI;

/// <summary>An exec command that a key press runs. Named after the original's input aliases.</summary>
public enum AiCommand : byte
{
    None = 0,
    Fire,
    AltFire,
    Jump,

    /// <summary>GadgetQuickChoice(Arg): a spy's quick launch of gadget slot Arg.</summary>
    GadgetQuickChoice,

    /// <summary>SelectGadget(Arg): gadget slot 0 to 3.</summary>
    SelectGadget,

    /// <summary>Selects the next gadget, as the wheel does. The only way to reach a fifth gadget.</summary>
    NextGadget,

    /// <summary>SwitchHeadset(Arg): 1 and 2 are the team's vision modes, 3 cycles.</summary>
    SwitchHeadset,

    GadTorcheSwitch,
    GadLaserSwitch,

    /// <summary>The co-op key (exec PerformCoopMvt, T): offer or take a boost or a hoist.</summary>
    PerformCoopMvt,

    /// <summary>The scope key (exec SwitchBinocularVision): a merc raises or lowers the rifle's scope.</summary>
    SwitchBinocularVision,
}

/// <summary>
/// One tick of a bot's input: the key bytes, the view and up to two exec commands. <see cref="ApplyTo"/> writes it as
/// the client's input layer does, so a bot acts only through a player's rules.
/// </summary>
public struct AiInput
{
    public byte BT_Up;
    public byte BT_Down;
    public byte BT_Left;
    public byte BT_Right;

    /// <summary>The crouch key. It toggles: press one tick, release the next.</summary>
    public byte bCrouch;

    public byte bRoll;
    public byte bUsing;
    public byte bFire;
    public byte bAltFire;
    public byte bFireMode;
    public byte bReload;
    public byte bUseBackToWall;

    /// <summary>The camouflage suit's key. It toggles on the press.</summary>
    public byte bCloak;

    /// <summary>The run toggle (the spy's walk and run speed mode).</summary>
    public bool FastSpeed;

    /// <summary>Controller rotation after this tick's mouse movement, when set.</summary>
    public FRotator? View;

    /// <summary>Direction the rifle fires along (MyDesiredRotation and LocalMyDesiredRotation), when set.</summary>
    public FRotator? Aim;

    public AiCommand Command1;
    public int Arg1;
    public AiCommand Command2;
    public int Arg2;

    public static AiInput Idle => default;

    /// <summary>Queues an exec command. At most two per tick: a third is dropped.</summary>
    public void Press(AiCommand command, int arg = 0)
    {
        if (Command1 == AiCommand.None)
        {
            Command1 = command;
            Arg1 = arg;
        }
        else if (Command2 == AiCommand.None)
        {
            Command2 = command;
            Arg2 = arg;
        }
    }

    /// <summary>True when any movement key is held.</summary>
    public readonly bool Moving => (BT_Up | BT_Down | BT_Left | BT_Right) != 0;

    /// <summary>Writes the input to <paramref name="pc"/> and runs the commands.</summary>
    public readonly void ApplyTo(SPlayerController pc)
    {
        pc.BT_Up = BT_Up;
        pc.BT_Down = BT_Down;
        pc.BT_Left = BT_Left;
        pc.BT_Right = BT_Right;
        pc.bCrouch = bCrouch;
        pc.bRoll = bRoll;
        pc.bUsing = bUsing;
        pc.bFire = bFire;
        pc.bAltFire = bAltFire;
        pc.bFireMode = bFireMode;
        pc.bReload = bReload;
        pc.bUseBackToWall = bUseBackToWall;
        pc.bCloak = bCloak;
        pc.bFastSpeed = FastSpeed;
        pc.aTurn = 0f;
        pc.aLookUp = 0f;

        // A sticky shock freezes the mouse (NativeComputeControlVariables with iDontUpdatePadInput), so the view and
        // aim stay.
        bool frozen = pc.iDontUpdatePadInput != 0;
        if (View is { } turned && !frozen && AiController.SteeredCam(pc) is { } cam)
        {
            // The mouse turns the cam (s_UseObject.UpdateRotation). Work out the movement that reaches this view in one
            // tick.
            float scale = Equipment.K.CamTurnScale * pc.fSensibiliteSouris * Sim.DeltaTime * pc.DesiredFOV /
                Equipment.K.CamTurnFovReference * Movement.MovementK.LookScale;
            pc.UseObjectMouseInput = true;
            if (scale > 0f)
            {
                pc.aTurn = Counts(turned.Yaw - cam.iYaw) / scale;
                pc.aLookUp = Counts(turned.Pitch - cam.iPitch) / scale;
            }
        }
        else if (View is { } view && !frozen)
        {
            pc.Rotation = view;
        }

        if (Aim is { } aim && !frozen && AiController.SteeredCam(pc) is null)
        {
            pc.MyDesiredRotation = aim;
            pc.LocalMyDesiredRotation = aim;
        }

        if (pc.Role == ENetRole.ROLE_Authority && !pc.XLevel.World.IsReplaying &&
            pc.XLevel.GetService<ITrainingInputSink>() is { } sink)
            sink.RecordInput(pc, TrainingInputCapture.Buttons(pc, TrainingInputSource.Bot));

        Run(pc, Command1, Arg1);
        Run(pc, Command2, Arg2);
    }

    /// <summary>The shortest signed turn, plus half a unit so that truncation lands on it.</summary>
    private static float Counts(int units)
    {
        int d = ((units + 32768) & 0xFFFF) - 32768;
        return d + (d > 0 ? 0.5f : d < 0 ? -0.5f : 0f);
    }

    private static void Run(SPlayerController pc, AiCommand command, int arg)
    {
        if (command != AiCommand.None && pc.Role == ENetRole.ROLE_Authority && !pc.XLevel.World.IsReplaying &&
            pc.XLevel.GetService<ITrainingInputSink>() is { } sink)
            sink.RecordAction(pc, new TrainingAction
            {
                Source = TrainingInputSource.Bot, Kind = TrainingActionKind.Exec,
                ServerTick = pc.XLevel.TickCount + (pc.XLevel.IsTicking ? 0 : 1),
                Command = command.ToString(), Argument = arg,
            });
        switch (command)
        {
            case AiCommand.Fire:
                pc.eventFire(0f);
                break;
            case AiCommand.AltFire:
                pc.eventAltFire(0f);
                break;
            case AiCommand.Jump:
                pc.eventJump();
                break;
            case AiCommand.GadgetQuickChoice:
                pc.eventGadgetQuickChoice(arg);
                break;
            case AiCommand.SelectGadget:
                pc.SelectGadget(arg);
                break;
            case AiCommand.NextGadget:
                if (pc.SBPawn is not { } pawn) break;
                Equipment.PawnInventory.NextGadget(pawn);
                pawn.SelectedGadget?.Load();
                break;
            case AiCommand.SwitchHeadset:
                pc.eventSwitchHeadset(arg);
                break;
            case AiCommand.GadTorcheSwitch:
                pc.eventGadTorcheSwitch();
                break;
            case AiCommand.GadLaserSwitch:
                pc.eventGadLaserSwitch();
                break;
            case AiCommand.PerformCoopMvt:
                pc.eventPerformCoopMvt();
                break;
            case AiCommand.SwitchBinocularVision:
                pc.eventSwitchBinocularVision();
                break;
        }
    }
}

/// <summary>
/// A bot's player object: a local viewport (UE2 UViewport) without a screen, so PlayerTick runs the input and movement
/// code on the server. Never the level's LocalPlayerController.
/// </summary>
public sealed class AiViewport : UViewport, OpenScct.Core.Engine.IHeadlessPlayer
{
    /// <summary>The kit the host chose for this bot, or null for the standard one.</summary>
    public BotGear? Gear { get; set; }

    /// <summary>The bot's place when its side's gadgets are dealt, or -1 for the standard kit.</summary>
    public int KitNumber { get; set; } = -1;

    /// <summary>True for a spy who is told where the mercs are. Their kit is for getting away, not for finding mercs.</summary>
    public bool KnowsMercs { get; set; }
}
