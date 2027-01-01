using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Combat;
using OpenScct.Game.SBase;
using OpenScct.Game.Svm;
using OpenScct.Provenance;

namespace OpenScct.Game.Equipment;

/// <summary>
/// The receiving side of the gadget calls (<see cref="GadgetNet"/>): the combat receivers hand over the calls they do
/// not know. Each returns true when it ran the call. Owner-to-server calls on another actor were already checked for
/// ownership by the combat receiver.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "Replicated function dispatch of the gadget port (the netcode spec owns the transport)")]
public static class GadgetNetReceive
{
    /// <summary>An owner-to-server call; <paramref name="PC"/> is the server's copy of the sender.</summary>
    public static bool FromOwner(SPlayerController PC, in CombatCall c)
    {
        Actor? target = c.Target;
        switch (c.Function.ToString())
        {
            case "DeployClone" when target is CloneGadget clone:
                clone.Deploy(PC, c.Rotation.Yaw);
                return true;
            case "StartMineHack" when target is MineHackGadget hack && c.Actor1 is SMines mine:
                hack.BeginHack(PC, mine);
                return true;
            case "CancelMineHack" when target is MineHackGadget hack:
                hack.CancelHack();
                return true;
            case "SpawnGaz" when target is SStickyCam cam:
                cam.SpawnGaz();
                return true;
            case "AskServerGiveObjectToPawn" when target is SGadget gad:
                OwnerGadgetCalls.Give(PC, gad, c.Actor1 as SBasePawn);
                return true;
            case "ServerStickyCamGas":
                PC.ServerStickyCamGas(c.Int1, c.Int2);
                return true;
            case "ServerSpawnStickyCam":
                PC.ServerSpawnStickyCam(target as SGadStickyCam, new ClassRef(c.Name1.ToString()), c.Vector1, c.Rotation, c.Int1, c.Actor1, c.Bool1);
                return true;
            case "ServerUpdateOrientableRotation":
                if (OwnsView(PC, c.Actor1)) PC.ServerUpdateOrientableRotation(c.Actor1 as SOrientableObject, c.Int1, c.Int2);
                return true;
            case "UseCamNetwork":
                PC.UseCamNetwork(c.Int1, c.Bool1);
                return true;
            case "CamNetworkSetFovOnServer":
                if (OwnsView(PC, c.Actor1) && c.Actor1 is SStickyCam zoomed)
                    PC.CamNetworkSetFovOnServer(zoomed, SvmMath.Clamp(c.Float1, zoomed.fMinFOV, SvmMath.Max(zoomed.fMaxFOV, PC.DefaultFOV)));
                return true;
            case "CamFire":
                // No part of the game sends this: the camera's gun is not in the released game.
                OwnerCallGuard.Refuse(PC, OwnerCheck.Camera);
                return true;
            case "CamNetworkSwitchVisionModeOnServer" when target is SBasePawn pawn:
                if (OwnsView(PC, c.Actor1)) PawnGadgets.CamNetworkSwitchVisionModeOnServer(pawn, c.Actor1 as SCamNetwork, c.Int1);
                return true;
            case "SetGasMaskUseOnServer" when target is SBasePawn pawn:
                PawnGadgets.SetGasMaskUseOnServer(pawn, c.Bool1);
                return true;
            case "SetDesiredGlassValue" when target is SBasePawn pawn:
                PawnVision.SetDesiredGlassValue(pawn, (byte)c.Int1, OwnerGadgetCalls.GlassSeconds(c.Float1), c.Int2);
                return true;
            case "SetPerturbationGlass" when target is SBasePawn pawn:
                PawnVision.SetPerturbationGlass(pawn, OwnerGadgetCalls.GlassSeconds(c.Float1), c.Vector1.X, c.Int2);
                return true;
            case "SetAmbientSoundOnServer" when target is SGadGasMask mask && ReferenceEquals(c.Actor1, PC.Pawn) && c.Actor1 is SBasePawn wearer:
                mask.SetAmbientSoundOnServer(wearer, (byte)c.Int1);
                return true;
            case "AskServerToRemoveOldestMine" when target is SGadMultiMinesLauncher launcher:
                launcher.AskServerToRemoveOldestMine(PC, (byte)c.Int1, c.Bool1);
                return true;
            case "SpawnMine" when target is SGadMultiMinesLauncher launcher && c.Actor1 is Pawn placer:
                OwnerGadgetCalls.SpawnMine(launcher, placer, new ClassRef(c.Name1.ToString()), c.Vector1, c.Rotation);
                return true;
            case "SpawnNoiseEmitter" when target is SGadNoiseEmitter snare && c.Actor1 is Pawn shooter:
                OwnerGadgetCalls.SpawnNoiseEmitter(snare, shooter, new ClassRef(c.Name1.ToString()), c.Vector1, c.Rotation, c.Actor2);
                return true;
            case "ThrowBullet" when target is SSpyBulletLauncher launcher:
                OwnerGadgetCalls.ThrowBullet(launcher, c.Vector1, c.Vector2);
                return true;
        }

        return false;
    }

    // A camera shot to pieces while the call was under way is null or on its way out: nothing to do.
    private static bool OwnsView(SPlayerController pc, Actor? camera) => camera is { bDeleteMe: false } &&
        (OwnerGadgetCalls.Uses(pc.SBPawn, camera) || OwnerCallGuard.Refuse(pc, OwnerCheck.Camera));

    /// <summary>A server-to-owner call; <paramref name="PC"/> is the owner's copy of the controller.</summary>
    public static bool FromServer(SPlayerController PC, in CombatCall c)
    {
        Actor? target = c.Target;
        switch (c.Function.ToString())
        {
            case "CloneFlash":
                PC.ApplyCloneFlash();
                return true;
            case "SpyGadgetMessage":
                GadgetHud.AddMessageToAuxiliaryStack(PC, c.Name1.ToString(), 2f);
                return true;
            case "TellClientToDecCharge" when target is SGadStickyCam gad:
                gad.TellClientToDecCharge();
                return true;
            case "LocalSystemMessage" when target is SGadNoiseEmitter snare:
                snare.LocalSystemMessage();
                return true;
            case "MyLocalMessage" when target is SSpyBulletLauncher launcher:
                launcher.MyLocalMessage();
                return true;
            case "TellClientToTestAndSetEMFVisible" when target is SBasePawn pawn:
                pawn.TellClientToTestAndSetEMFVisible(c.Bool1);
                return true;
            case "CleanStickyCamOnClient":
                PC.CleanStickyCamOnClient();
                return true;
            case "LoseStickyCam":
                PC.LoseStickyCam((byte)c.Int1);
                return true;
            case "AddImpact":
                ImpactManager.AddImpactHere(PC.XLevel, c.Name1, c.Vector1, c.Rotation, c.Actor1, c.Bool1);
                return true;
            case "ReloadStickyCam":
                PC.ReloadStickyCam((byte)c.Int1);
                return true;
            case "SetHudPerturbation":
                PC.SetHudPerturbation(c.Float1);
                return true;
            case "AddGPOOnHud":
                PC.AddGPOOnHud(c.Vector1);
                return true;
            case "RemoveGPOFromHud":
                PC.RemoveGPOFromHud(c.Vector1);
                return true;
            case "ClientChaffed":
                PC.eventClientChaffed();
                return true;
            case "ReloadMine":
                PC.ReloadMine(c.Actor1);
                return true;
            case "TellClientToAddGadgetCharge":
                PC.TellClientToAddGadgetCharge(c.Int1, c.Int2);
                return true;
            case "CamNetworkSwitchVisionModeOnAllClients" when target is SBasePawn pawn:
                PawnGadgets.CamNetworkSwitchVisionModeOnAllClients(pawn, c.Actor1 as SCamNetwork, c.Int1);
                return true;
            case "SetDesiredGlassValueOnClients" when target is SBasePawn pawn:
                PawnVision.ClientDesiredGlassValue(pawn, (byte)c.Int1, c.Float1, c.Int2, c.Bool1);
                return true;
            case "InitialCloakState" when target is SBasePawn pawn:
                PawnVision.ClientInitialGlass(pawn, (byte)c.Int1, (byte)c.Int2, c.Float1, c.Vector1.X, c.Vector1.Y);
                return true;
            case "SetPerturbationGlassOnClients" when target is SBasePawn pawn:
                PawnVision.ClientPerturbationGlass(pawn, c.Float1, c.Vector1.X, c.Int2);
                return true;
            case "UpdateRemoveMineUsabilityOnClient" when target is SGadMultiMinesLauncher launcher:
                launcher.UpdateRemoveMineUsabilityOnClient(c.Bool1);
                return true;
        }

        return false;
    }
}
