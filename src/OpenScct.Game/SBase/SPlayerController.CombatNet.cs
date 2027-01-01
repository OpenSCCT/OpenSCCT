using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Combat;
using OpenScct.Game.Equipment;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The receiving side of the combat and equipment calls (Combat/ICombatNet.cs): the network layer hands each arrived
// CombatCall to the receiving machine's copy of the sending or owning controller. Owner-to-server calls that run on
// another actor are accepted only for actors this player owns (as the original's connection ownership test).
public partial class SPlayerController
{
    /// <summary>True when <paramref name="A"/> belongs to this player: itself, its pawn, or an actor owned by them.</summary>
    public bool OwnsActor(Actor? A)
    {
        for (Actor? a = A; a is not null; a = a.Owner)
        {
            if (ReferenceEquals(a, this) || ReferenceEquals(a, Pawn) || (a is Pawn p && ReferenceEquals(p.Controller, this)))
            {
                return true;
            }
        }

        return A is not null && A.Instigator is { } inst && ReferenceEquals(inst.Controller, this);
    }

    /// <summary>
    /// Runs an arrived combat call. <paramref name="FromOwner"/> is true for an owner-to-server call (this is the
    /// server's copy of the sender) and false for a server-to-owner call (this is the owner's copy).
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "Replicated function dispatch of the combat port (the netcode spec owns the transport)")]
    public void ReceiveCombatCall(in CombatCall Call, bool FromOwner)
    {
        if (FromOwner)
        {
            ReceiveFromOwner(Call);
        }
        else
        {
            ReceiveFromServer(Call);
        }
    }

    // Ownership can outlive possession while a corpse or its equipment is still replicated. A delayed shot
    // must belong to the current living pawn before it can consume a shot number, trace or produce effects.
    private bool CanReceiveWeaponShot(SWeapon weapon) =>
        Pawn is SBasePawn { Health: > 0, bDeleteMe: false } pawn && !weapon.bDeleteMe &&
        ReferenceEquals(weapon.Instigator, pawn) && ReferenceEquals(pawn.Controller, this);

    // Every call here is a claim by another machine. The checks are in OwnerCallGuard, SPlayerController.OwnerCalls.cs
    // and the called gadget or weapon (spec/combat/damage-pipeline.md, "Owner calls").
    private void ReceiveFromOwner(in CombatCall c)
    {
        if (!OwnerCallGuard.IsSane(c))
        {
            OwnerCallGuard.Refuse(this, OwnerCheck.BadNumber);
            return;
        }

        Actor? target = c.Target;
        if (target is not null && !OwnsActor(target))
        {
            // DamagePawn_C2S runs on this controller; Target is the victim argument, not the RPC receiver.
            // The charge is reported by its owner, unlike the server's berserk contact damage.
            if (c.Function == CNAME_DamagePawn_C2S) ReceiveOwnerChargeHit(c);
            return;
        }

        switch (c.Function.ToString())
        {
            case "PawnTakeDamage":
            case "DamagePawn_C2S" when ReferenceEquals(target, Pawn):
                ReceiveOwnerSelfDamage(c);
                break;
            case "ServerSetVelocityAndOrientationForBlast":
                ReceiveOwnerBlastFlight(c.Vector1);
                break;
            case "ServerSetVelocityForDyingPawn":
                ReceiveOwnerDyingPush(c.Vector1);
                break;
            case "AskServerToReanimatePawn":
                AskServerToReanimatePawn(c.Actor1 as SBasePawn);
                break;
            case "ReplicateMate" when target is SMateInteraction mateEntry:
                mateEntry.ReplicateMate(c.Actor1 as SBasePawn);
                break;
            case "AskServerToGrabPawn" when c.Actor1 is SBasePawn grabbed && CanGrab():
                AskServerToGrabPawn(grabbed);
                break;
            case "AskServerToGrabPawnFromLedge" when c.Actor1 is SBasePawn pulled:
                AskServerToGrabPawnFromLedge(pulled);
                break;
            case "AskServerToUnGrabPawn" when CanReleaseGrab((GrabReleaseMethode_)c.Int1):
                AskServerToUnGrabPawn((GrabReleaseMethode_)c.Int1);
                break;
            case "AskServerToUnGrabPawnAndFreeGuy" when CanReleaseGrab((GrabReleaseMethode_)c.Int1):
                AskServerToUnGrabPawnAndFreeGuy((GrabReleaseMethode_)c.Int1);
                break;
            case "AskServerToElbowAttack" when c.Actor1 is SBasePawn elbowed && CanElbow(elbowed):
                AskServerToElbowAttack(elbowed, c.Int1, c.Actor2 as Pawn, c.Vector1, c.Vector2, c.DamageType);
                break;
            case "AskServerToTerminatePawn" when c.Actor1 is SBasePawn finished:
                AskServerToTerminatePawn(finished);
                break;
            case "TellServerForDropAttack" when c.Actor1 is SBasePawn dropped:
                ReceiveOwnerDrop(dropped);
                break;
            case "TellServerToFallAttack" when c.Actor1 is SBasePawn fallenOn:
                ReceiveOwnerFallHit(fallenOn);
                break;
            // GrabSendServerCounterValue is left out on purpose: no part of the game sends it (spy-grab.md rule 28), and
            // it would let one side pick the winning number.
            case "SetEMFToServer" when target is SBasePawn pawn:
                PawnVision.SetEMFToServer(pawn);
                break;
            case "UnSetEMFToServer" when target is SBasePawn pawn:
                PawnVision.UnSetEMFToServer(pawn);
                break;
            case "ServerSound" when target is SWeapon weapon:
                weapon.ReceiveOwnerSound(new AssetRef(c.Name1.ToString()), c.Bool1);
                break;
            case "ServerSelectedGadget" when ReferenceEquals(target, Pawn) && target is SBasePawn selectionPawn:
                PawnInventory.ReceiveSelection(selectionPawn, c.Actor1 as SGadget);
                break;
            case "DestroyGPO":
                DestroyGPO(c.Actor1 as SBasicGamePlayObject, c.Int1, c.DamageType);
                break;
            case "ReloadCarriedPrimary" when target is SWeaponDefense primary:
                primary.ReceiveOwnerReload(c.Int1);
                break;
            case "ServerSetAccurateRotation" when target is SWeaponDefense rifle:
                rifle.ServerSetAccurateRotation(c.Rotation.Yaw, c.Rotation.Pitch, c.Rotation.Roll);
                break;
            case "ServerFireWeapon" when target is SWeapon weapon && CanReceiveWeaponShot(weapon):
                // The shot's number and whether its impacts were predicted (spec/net/lag-compensation.md).
                if (c.Int2 <= weapon.ShotCounter)
                {
                    OwnerCallGuard.Refuse(this, OwnerCheck.ShotNumber);
                    break;
                }
                weapon.BeginClientShot(c.Int2, c.Bool1, c.Float1);
                try { weapon.ServerFireWeapon(c.Int1); }
                finally { weapon.EndClientShot(); }
                break;
            case "ServerSetROF" when target is SWeaponDefense rifle:
                rifle.ServerSetROF((SRateOfFireMode)c.Int1);
                break;
            case "ServerSwitchLaser" when target is SWeaponAttaque pistol:
                pistol.ServerSwitchLaser(c.Bool1);
                break;
            case "ServerFireWeaponWithLocation" when target is SWeaponAttaque pistol && CanReceiveWeaponShot(pistol):
                pistol.ReceiveOwnerShot(c.Int1, c.Bool1, c.Vector1, c.Rotation);
                break;
            case "TorcheON" when target is SGadTorche torch:
                torch.TorcheON();
                break;
            case "TorcheOFF" when target is SGadTorche torch:
                torch.TorcheOFF();
                break;
            case "Malfunction" when target is SGadTorche torch:
                torch.ReceiveOwnerMalfunction(c.Float1);
                break;
            case "TorcheON" when target is SGadTorcheLaser laser:
                laser.TorcheON();
                break;
            case "TorcheOFF" when target is SGadTorcheLaser laser:
                laser.TorcheOFF();
                break;
            case "ThrowSpyBullet" when target is SGadTorcheLaser laser:
                laser.ThrowSpyBullet(c.Actor1 as SBasePawn);
                break;
            case "FullReload" when target is SGadget gadget:
                gadget.ReceiveOwnerFullReload();
                break;
            case "ServerDecCharge" when target is SGadget gadget:
                gadget.ReceiveOwnerDecCharge();
                break;
            case "ServerAddCharge" when target is SGadget gadget:
                gadget.ReceiveOwnerAddCharge(c.Int1);
                break;
            case "ActivateBombTarget" when target is SGadBomb bomb:
                bomb.ReceiveOwnerActivate();
                break;
            case "ThrowGren" when target is SGadGrenLauncher launcher:
                launcher.ServerThrowGren(c.Int1, c.Vector1, c.Rotation, c.Bool1);
                break;
            case "UseBulletSet" when target is SGadTazerLauncher taser:
                if (taser.TakeOwnerUse(needsCharge: false)) taser.UseBulletSet();
                break;
            case "ServerSpawnInventory" when target is SBasePawn pawn:
                Loadouts.ServerSpawnInventory(pawn, new ClassRef(c.Name1.ToString()));
                break;
            case "ServerSpawnWeapon" when target is SBasePawn pawn:
                Loadouts.ServerSpawnWeapon(pawn, new ClassRef(c.Name1.ToString()));
                break;
            case "ServerRemoteHack":
                ServerRemoteHack(c.Actor1);
                break;
            case "ServerChangeGear":
                ServerChangeGear();
                break;
            case "UpdateMinimapParams":
                // PlayerReplicationInfo.UpdateMinimapParams from the strategic map page (spec/hud/strategic-map.md).
                PlayerReplicationInfo?.UpdateMinimapParams();
                break;
            case "Throw" when target is SGamePlayObject thrown:
                // SGamePlayObject.Throw (reliable owner to server): the hand item released by ThrowObject.
                // Only the thing in his hand, no harder than a full charge throws it.
                if (!ReferenceEquals(SBPawn?.HandItem, thrown) || SBPawn is not { Health: > 0 })
                {
                    OwnerCallGuard.Refuse(this, OwnerCheck.Throw);
                    break;
                }

                thrown.eventThrow(this, Capped(c.Vector1, OpenScct.Game.Equipment.K.OwnerThrowFastest));
                break;
            case "ReplicateSpecialsChatOnServer":
                ReplicateSpecialsChatOnServer(c.Int1 != 0 ? (byte)1 : (byte)0);
                break;
            case "ServerSetAutoHackComms":
                ServerSetAutoHackComms(c.Bool1);
                break;
            case "ServerSetVoiceChatTarget":
                ServerSetVoiceChatTarget(c.Actor1 as Pawn);
                break;
            case "ServerClearVoiceChatTarget":
                ServerClearVoiceChatTarget();
                break;
            case "ServerSetVoiceComWhenGrabbing":
                ServerSetVoiceComWhenGrabbing(c.Bool1);
                break;
            default:
                GadgetNetReceive.FromOwner(this, c);
                break;
        }
    }

    private void ReceiveFromServer(in CombatCall c)
    {
        switch (c.Function.ToString())
        {
            case "WeaponAmmoState" when c.Target is SWeaponDefense checkedWeapon:
                if (c.Int3 == checkedWeapon.ShotCounter) { checkedWeapon.ClipAmmo = c.Int1; checkedWeapon.Ammo = c.Int2; }
                break;

            case "ClientDamage":
                ClientDamage(c.Vector1, c.DamageType, c.Vector2, c.Actor1 as Pawn);
                break;
            case "PlayAnimDmg":
                PlayAnimDmg(c.Int1, c.Vector1);
                break;
            case "PlayAnimDeath":
                PlayAnimDeath(c.Vector1, c.Int1);
                break;
            case "TellClientServerWaitForFatalBlast":
                TellClientServerWaitForFatalBlast();
                break;
            case "ClientStopBinoculars":
                ClientStopBinoculars();
                break;
            case "ClientStickyShock":
                ClientStickyShock(c.Int1, c.Bool1, c.Int2 != 0);
                break;
            case "ClientChargeKnockback":
                ClientChargeKnockback(c);
                break;
            case "ClientChargeLanding":
                ClientChargeLanding(c);
                break;
            case "ClientKnockoutTimer":
                ClientKnockoutTimer();
                break;
            case "Client_Jammed":
                Client_Jammed(c.Actor1 as Pawn);
                break;
            case "GoInSmoke":
                eventGoInSmoke(c.Float1, c.Vector1.X, c.Vector1.Y, c.Vector1.Z);
                break;
            case "GrabServerReleaseRequest":
                GrabServerReleaseRequest((GrabReleaseMethode_)c.Int1);
                break;
            case "GrabReleaseRefused":
                GrabReleaseRefused();
                break;
            case "ClientStopRM":
                eventClientStopRM(c.Int1);
                break;
            case "ElbowRefused":
                ElbowRefused();
                break;
            case "GrabAborted":
                GrabAborted();
                break;
            case "PCChangeClientStateForMercGrabbedFromLedge" when c.Actor1 is SBasePawn ledgeSpy:
                PCChangeClientStateForMercGrabbedFromLedge(c.Vector2.X, c.Vector2.Y, ledgeSpy, c.Vector1, c.Int1);
                break;
            case "TellClientToStickyBlast":
                TellClientToStickyBlast(c.Actor1);
                break;
            case "ForceRotateTo" when IsElbowPredicted:
                // The attacker has turned already.
                break;
            case "ForceRotateTo":
                ForceRotateTo(c.Rotation, c.Int1, c.Int2);
                break;
            case "Client_Vibration_Charge_Obstacle":
                Client_Vibration_Charge_Obstacle();
                break;
            case "ServerSendAnEvent":
                ServerSendAnEvent((SentEventType_)c.Int1);
                break;
            case "MirrorStateForRepos":
                MirrorStateForRepos(c.Name1, c.Vector1, c.Int1);
                break;
            case "UpdateInventory" when c.Target is SBasePawn pawn && ReferenceEquals(pawn, Pawn):
                Loadouts.UpdateInventory(pawn, (EGameMode)c.Int1);
                break;
            case "ClientGearChangeResult":
                XLevel?.GetService<IGearChangeFeedback>()?.GearChangeAnswered((GearChangeResult)c.Int1, c.Float1);
                break;
            default:
                GadgetNetReceive.FromServer(this, c);
                break;
        }
    }
}
