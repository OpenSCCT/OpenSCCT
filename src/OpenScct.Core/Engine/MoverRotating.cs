using OpenScct.Core.Uc;
using OpenScct.Provenance;

namespace OpenScct.Core.Engine;

/// <summary>
/// Engine.MoverRotating: a Mover whose legs also turn it (spec/devices/mover-rotating.md). Packs the start rotation for
/// clients (SimOldRotPitch/Yaw/Roll). All movers of the same Tag form one return group without a leader.
/// </summary>
public partial class MoverRotating
{
    /// <summary>As Mover.Timer, and a client also snaps its rotation to RealRotation when it corrects.</summary>
    [Uc("Engine.MoverRotating.Timer", Sha1 = "c017263bab019aecadce7edb3bd3dfac3665fda8")]
    [PortOf("uc:Engine.MoverRotating:Timer", Spec = "spec/devices/mover-rotating.md#rules")]
    [PortOf("rep:Engine.MoverRotating.RealRotation", Spec = "spec/devices/mover-rotating.md#network")]
    protected internal override void Timer()
    {
        if (!Velocity.IsZero())
        {
            bClientPause = false;
            return;
        }

        if (Level.NetMode == ENetMode.NM_Client)
        {
            if (ClientUpdate == 0)
            {
                if (bClientPause)
                {
                    if ((RealPosition - Location).Size() > MoverK.ClientSnapDistance)
                    {
                        SetLocation(RealPosition);
                    }
                    else
                    {
                        RealPosition = Location;
                    }

                    Rotation = RealRotation;
                    bClientPause = false;
                }
                else if (RealPosition != Location)
                {
                    bClientPause = true;
                }
            }
            else
            {
                bClientPause = false;
            }
        }
        else
        {
            RealPosition = Location;
            RealRotation = Rotation;
        }
    }

    /// <summary>Mover.InterpolateTo, and the start rotation goes to clients in SimOldRotPitch/Yaw/Roll.</summary>
    [Uc("Engine.MoverRotating.InterpolateTo", Sha1 = "cf7f58abd8f44de152a010c3045e21abfc950e98")]
    [PortOf("uc:Engine.MoverRotating:InterpolateTo", Spec = "spec/devices/mover-rotating.md#rules")]
    [PortOf("rep:Engine.MoverRotating.SimOldRotPitch", Spec = "spec/devices/mover-rotating.md#network")]
    [PortOf("rep:Engine.MoverRotating.SimOldRotYaw", Spec = "spec/devices/mover-rotating.md#network")]
    [PortOf("rep:Engine.MoverRotating.SimOldRotRoll", Spec = "spec/devices/mover-rotating.md#network")]
    public override void InterpolateTo(int NewKeyNum, float Seconds)
    {
        base.InterpolateTo(NewKeyNum, Seconds);
        SimOldRotYaw = OldRot.Yaw;
        SimOldRotPitch = OldRot.Pitch;
        SimOldRotRoll = OldRot.Roll;
    }

    /// <summary>Mover.KeyFrameReached, without the StopSound, and the server also keeps RealRotation.</summary>
    [Uc("Engine.MoverRotating.KeyFrameReached", Sha1 = "6d5a6d0e2fd5f06b66051dbbe8c7169b6d22eedb")]
    [PortOf("uc:Engine.MoverRotating:KeyFrameReached", Spec = "spec/devices/mover-rotating.md#rules")]
    public override void KeyFrameReached()
    {
        int OldKeyNum = PreviousKey;
        PreviousKey = CurrentKey;
        PhysAlpha = 0f;
        ClientUpdate--;
        if (CurrentKey > 0 && CurrentKey < OldKeyNum)
        {
            InterpolateTo(CurrentKey - 1, MoveTime);
        }
        else if (CurrentKey < KeyCount - 1 && CurrentKey > OldKeyNum)
        {
            InterpolateTo(CurrentKey + 1, MoveTime);
        }
        else
        {
            AmbientSound = AssetRef.None;
            if (ClientUpdate == 0 && Level.NetMode != ENetMode.NM_Client)
            {
                RealPosition = Location;
                RealRotation = Rotation;
            }
        }
    }

    /// <summary>
    /// Runs Mover.BeginPlay a second time, because the script calls Super.BeginPlay after its own copy of the first
    /// half. Then sets the current key's pose, RealRotation, and the Tag as return group with no leader.
    /// </summary>
    [Uc("Engine.MoverRotating.BeginPlay", Sha1 = "1b782c8258bb3a30b370cfef59f0c7e2dbd3f944")]
    [PortOf("uc:Engine.MoverRotating:BeginPlay", Spec = "spec/devices/mover-rotating.md#rules")]
    protected internal override void BeginPlay()
    {
        OriginalDelayTime = DelayTime;
        OriginalDelayTimeLastKey = DelayTimeLastKey;
        OriginalMoveTime = MoveTime;
        OriginalStayOpenTime = StayOpenTime;
        OriginalMoverEncroachType = MoverEncroachType;
        if (!AntiPortalTag.IsNone)
        {
            foreach (AntiPortalActor antiPortal in XLevel.AllActors<AntiPortalActor>(AntiPortalTag))
            {
                AntiPortals.Add(antiPortal);
            }
        }

        if (Level.NetMode != ENetMode.NM_Standalone)
        {
            SetTimer(Level.NetMode == ENetMode.NM_Client ? MoverK.ClientTimer : MoverK.ServerTimer, true);
            if (Role < ENetRole.ROLE_Authority)
            {
                return;
            }
        }

        base.BeginPlay();
        CurrentKey = SvmMath.Clamp(CurrentKey, 0, KeyCapacity - 1);
        PhysAlpha = 0f;
        Location = BasePos + KeyPosition(CurrentKey);
        Rotation = BaseRot + KeyRotation(CurrentKey);
        if (Level.NetMode != ENetMode.NM_Client)
        {
            RealPosition = Location;
            RealRotation = Rotation;
        }

        if (ReturnGroup.IsNone)
        {
            ReturnGroup = Tag;
        }

        Leader = null;
        Follower = null;
    }

    /// <summary>
    /// Client start of a leg, with the start rotation from the replicated SimOldRotPitch/Yaw/Roll instead of the
    /// current one.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "AMoverRotating net receive not decoded: the SimOldRot fields exist only to carry the start rotation, so they are taken as OldRot")]
    public override void ClientStartInterpolation()
    {
        base.ClientStartInterpolation();
        OldRot = new FRotator(SimOldRotPitch, SimOldRotYaw, SimOldRotRoll);
    }
}
