using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Objectives;

/// <summary>Which state the stand-spot walk ends in (<c>s_FlagAndDropZone_GoTo.TopSynchro</c>).</summary>
public enum EFlagWalkEnd
{
    /// <summary>The entry is a pickup: s_Pickup with SA_PICKUP_FLAG.</summary>
    Pickup,

    /// <summary>The entry is a drop zone: s_PutFlagInDropZone with SA_DROP_FLAG.</summary>
    PutInDropZone,
}

/// <summary>
/// The controller side of carrying the disk (spec/objectives/disk-flag.md rules 9 to 29), without its animations.
/// </summary>
public static class DiskCarryRules
{
    /// <summary>
    /// DiscardFlag (server, rule 16): drops the carried disk and tells everyone while its objective is open.
    /// </summary>
    [Uc("SBase.SPlayerController.DiscardFlag", Sha1 = "85339f5e50a804c7938b67aafb573ad047052934")]
    [PortOf("uc:SBase.SPlayerController:DiscardFlag", Spec = "spec/objectives/disk-flag.md#rules")]
    public static void DiscardFlag(SPlayerController pc)
    {
        if (pc.Pawn is not SBasePawn { CarriedFlag: { } flag } pawn)
        {
            return;
        }

        if (flag.Objective is not { ObjectiveTaken: true })
        {
            ObjectiveMessages.Broadcast(pc, K.MsgDataDropped, flag);
        }

        flag.eventThrow(pc, pawn.Velocity);
        pawn.CarriedFlag = null;
    }

    /// <summary>PickupFlag (server, rule 22): a spy who touches a resting disk takes it at once.</summary>
    [Uc("SBase.SPlayerController.PickupFlag", Sha1 = "192acb31778ace15c728b36999e8bf6c124ff5ad")]
    [PortOf("uc:SBase.SPlayerController:PickupFlag", Spec = "spec/objectives/disk-flag.md#rules")]
    public static void PickupFlag(SPlayerController pc, SFlag flag)
    {
        if (pc.Pawn is not SBasePawn pawn)
        {
            return;
        }

        if (pawn.CarriedFlag is not null)
        {
            DiscardFlag(pc);
        }

        pawn.CarriedFlag = flag;
        flag.eventNotifyPickup(pc);
        ObjectiveNatives.DetachFromBone(flag);
        ObjectiveNatives.AttachToBone(pawn, flag, flag.bPS2Objective ? SFlag.Ps2CarryBone : K.BoneThigh);
        flag.RelativeLocation = flag.bPS2Objective ? SFlag.Ps2CarryOffset : K.ThighOffset;
        flag.RelativeRotation = flag.bPS2Objective ? SFlag.Ps2CarryRotation : K.ThighRotationTouch;
    }

    /// <summary>
    /// SetHandItemFromInteraction (server, rule 11): takes the object behind a menu pickup. A second disk drops the
    /// first. Other objects need a free hand.
    /// </summary>
    [Uc("SBase.SPlayerController.SetHandItemFromInteraction", Sha1 = "8aeb893503f573519f72df7564def7e16d843df1")]
    [PortOf("uc:SBase.SPlayerController:SetHandItemFromInteraction", Spec = "spec/objectives/disk-flag.md#rules")]
    public static void SetHandItemFromInteraction(SPlayerController pc, SInteractObject? IntObj)
    {
        if (pc.Pawn is not SBasePawn pawn || pawn.HandItem is not null || IntObj?.Owner is not SGamePlayObject item)
        {
            return;
        }

        if (item.Owner is PlayerController)
        {
            return;
        }

        if (item is SFlag flag)
        {
            if (pawn.CarriedFlag is not null)
            {
                DiscardFlag(pc);
            }

            pawn.CarriedFlag = flag;
            flag.eventNotifyPickup(pc);
            return;
        }

        // Disk Hunt (disk-hunt.md rule 7): the disk joins the front of the pawn's disks and stays the hand item until
        // the pickup animation ends. The spy's PRI shows how many they carry.
        if (item is SDisk disk)
        {
            pawn.Disks.Insert(0, disk);
            disk.eventNotifyPickup(pc);
            pawn.HandItem = disk;
            if (pc.PlayerReplicationInfo is { } pri)
            {
                pri.iNbObjectivesTaken = pawn.Disks.Count;
            }

            return;
        }

        pawn.HandItem = item;
        item.eventNotifyPickup(pc);
    }

    /// <summary>
    /// s_FlagAndDropZone_GoTo.BeginState (rules 9 and 27): walk to the disk's or drop zone's stand spot.
    /// </summary>
    [Uc("SBase.SPlayerController.s_FlagAndDropZone_GoTo.BeginState", Sha1 = "31ee4c89e68649fccce0ce7534fe42e796807626")]
    [PortOf("uc:SBase.SPlayerController:s_FlagAndDropZone_GoTo.BeginState", Spec = "spec/objectives/disk-flag.md#rules")]
    public static bool GoToBeginState(SPlayerController pc, out FVector Facing)
    {
        Facing = default;
        if (pc.IManager?.GetCurrentInteraction() is not { } entry || pc.Pawn is not { } pawn)
        {
            return false;
        }

        SFlag.GetStandSpot(entry, pawn, out FVector spot, out Facing);
        if (pawn is SBasePawn sp)
        {
            sp.vVandammePos = spot;
        }

        return true;
    }

    /// <summary><c>s_FlagAndDropZone_GoTo.TopSynchro</c> (rules 10 and 27): which action the walk ends in.</summary>
    [Uc("SBase.SPlayerController.s_FlagAndDropZone_GoTo.TopSynchro", Sha1 = "19d8027a0c3c321887d60fcb084ddc3af4aca626")]
    [PortOf("uc:SBase.SPlayerController:s_FlagAndDropZone_GoTo.TopSynchro", Spec = "spec/objectives/disk-flag.md#rules")]
    public static EFlagWalkEnd WalkEnd(SPlayerController pc) =>
        pc.IManager?.GetCurrentInteraction() is SPickupInteraction ? EFlagWalkEnd.Pickup : EFlagWalkEnd.PutInDropZone;

    /// <summary><c>s_Pickup.BeginState</c> on the local player: asks the server for the selected object.</summary>
    [Uc("SBase.SPlayerController.s_Pickup.BeginState", Sha1 = "dbcba74040c53d7ef0faac015aedd5274f50ec41")]
    [PortOf("uc:SBase.SPlayerController:s_Pickup.BeginState", Spec = "spec/objectives/disk-flag.md#rules")]
    public static void PickupBeginState(SPlayerController pc) =>
        SetHandItemFromInteraction(pc, pc.IManager?.GetCurrentInteraction());

    /// <summary>AnimNotifyPickup (server, rule 14): with an empty hand the carried disk goes to the hand.</summary>
    [Uc("SBase.SBasePawn.AnimNotifyPickup", Sha1 = "fe3cdef63349f279d0c093dd65b3a078e4dae5fc")]
    [PortOf("uc:SBase.SBasePawn:AnimNotifyPickup", Spec = "spec/objectives/disk-flag.md#rules")]
    public static void AnimNotifyPickup(SBasePawn pawn)
    {
        if (pawn.Role != ENetRole.ROLE_Authority)
        {
            return;
        }

        // A hand item goes to the hand. A Disk Hunt disk also frees the hand (disk-hunt.md rule 10).
        if (pawn.HandItem is { } item)
        {
            if (item is SDisk)
            {
                pawn.HandItem = null;
            }

            ObjectiveNatives.AttachToBone(pawn, item, K.BoneHand);
            item.RelativeLocation = Modes.K.HandItemOffset;
            item.RelativeRotation = Modes.K.HandItemRotation;
            return;
        }

        if (pawn.CarriedFlag is { } flag)
        {
            ObjectiveNatives.AttachToBone(pawn, flag, K.BoneHand);
            flag.RelativeLocation = K.HandOffset;
            flag.RelativeRotation = K.HandRotationPickup;
        }
    }

    /// <summary><c>s_Pickup.EndState</c> (server, rule 14): the disk moves to the thigh.</summary>
    [Uc("SBase.SPlayerController.s_Pickup.EndState", Sha1 = "974d465f9b303f25b1ba69542ff802acea6ffd03")]
    [PortOf("uc:SBase.SPlayerController:s_Pickup.EndState", Spec = "spec/objectives/disk-flag.md#rules")]
    public static void PickupEndState(SPlayerController pc)
    {
        if (pc.Role != ENetRole.ROLE_Authority || pc.Pawn is not SBasePawn pawn)
        {
            return;
        }

        if (pawn.CarriedFlag is { } flag)
        {
            ObjectiveNatives.AttachToBone(pawn, flag, flag.bPS2Objective ? SFlag.Ps2CarryBone : K.BoneThigh);
            flag.RelativeLocation = flag.bPS2Objective ? SFlag.Ps2CarryOffset : K.ThighOffset;
            flag.RelativeRotation = flag.bPS2Objective ? SFlag.Ps2CarryRotation : K.ThighRotationMenu;
        }
        else if (pawn.Disks.Count > 0 && pawn.Disks[0] is { } disk)
        {
            // Disk Hunt (disk-hunt.md rule 10): the newest disk rides on the thigh.
            ObjectiveNatives.DetachFromBone(disk);
            ObjectiveNatives.AttachToBone(pawn, disk, K.BoneThigh);
            disk.RelativeLocation = Modes.K.DiskThighOffset;
            disk.RelativeRotation = Modes.K.DiskThighRotation;
        }
    }

    /// <summary>s_PutFlagInDropZone.BeginState (server, rule 28): the disk goes to the hand for the drop.</summary>
    [Uc("SBase.SPlayerController.s_PutFlagInDropZone.BeginState", Sha1 = "e1808c056a94193a2fc49a39677329ec1dee81e0")]
    [PortOf("uc:SBase.SPlayerController:s_PutFlagInDropZone.BeginState", Spec = "spec/objectives/disk-flag.md#rules")]
    public static void PutFlagBeginState(SPlayerController pc)
    {
        if (pc.Role == ENetRole.ROLE_Authority && pc.Pawn is SBasePawn { CarriedFlag: { } flag } pawn)
        {
            ObjectiveNatives.AttachToBone(pawn, flag, K.BoneHand);
            flag.RelativeLocation = K.HandOffset;
            flag.RelativeRotation = K.HandRotationDrop;
            SFlagDropZone? nearest = null;
            foreach (Actor? zone in flag.DropZone)
            {
                if (zone is SFlagDropZone it && (nearest is null ||
                    (it.Location - pawn.Location).SizeSquared() < (nearest.Location - pawn.Location).SizeSquared()))
                {
                    nearest = it;
                }
            }

            nearest?.CloseAfterDrop();
        }
    }

    /// <summary>s_PutFlagInDropZone.EndState (server, rule 28): a disk still in the hand is delivered.</summary>
    [Uc("SBase.SPlayerController.s_PutFlagInDropZone.EndState", Sha1 = "e4bd696c055d00b0c585b452ccdbc26d25fded83")]
    [PortOf("uc:SBase.SPlayerController:s_PutFlagInDropZone.EndState", Spec = "spec/objectives/disk-flag.md#rules")]
    public static void PutFlagEndState(SPlayerController pc)
    {
        if (pc.Role != ENetRole.ROLE_Authority || pc.Pawn is not SBasePawn { CarriedFlag: { } flag } pawn)
        {
            return;
        }

        if (flag.AttachmentBone == K.BoneHand)
        {
            flag.eventThrow(pc, FVector.Zero);
            flag.eventTakeObjective();
            pawn.CarriedFlag = null;
            if (flag.bHidden)
            {
                // Delivered and out of play: it left s_Flying before it could come to rest.
                flag.Velocity = FVector.Zero;
                flag.SetPhysics(EPhysics.PHYS_None);
            }
        }
    }

    /// <summary>
    /// s_PutFlagInDropZone.PawnTakeDamage (rule 29): putting the disk back on the thigh cancels the delivery.
    /// </summary>
    [Uc("SBase.SPlayerController.s_PutFlagInDropZone.PawnTakeDamage", Sha1 = "ff41057029808fb6dc2380acf2921f5c78aed792")]
    [PortOf("uc:SBase.SPlayerController:s_PutFlagInDropZone.PawnTakeDamage", Spec = "spec/objectives/disk-flag.md#rules")]
    public static void PutFlagTakeDamage(SPlayerController pc)
    {
        if (pc.Pawn is SBasePawn { CarriedFlag: { } flag } pawn)
        {
            ObjectiveNatives.AttachToBone(pawn, flag, flag.bPS2Objective ? SFlag.Ps2CarryBone : K.BoneThigh);
            flag.RelativeLocation = flag.bPS2Objective ? SFlag.Ps2CarryOffset : K.ThighOffset;
            flag.RelativeRotation = flag.bPS2Objective ? SFlag.Ps2CarryRotation : K.ThighRotationTouch;
        }

        if (ObjectiveNatives.IsAlive(pc))
        {
            ObjectiveNatives.MirrorState(pc, K.s_PlayerWalkingSt0H);
        }
    }
}
