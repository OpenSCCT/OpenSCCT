using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.Objectives;

/// <summary>What a spy near a bomb target can do next with the modem (OpenSCCT's HUD line and Use key).</summary>
public enum Ps2ModemStep : byte
{
    None,

    /// <summary>The modem is carried and not selected.</summary>
    Select,

    /// <summary>The wall in front is right: the gadget button places it.</summary>
    Place,

    /// <summary>It is selected. There is no wall of the target in front.</summary>
    FaceWall,

    /// <summary>His modem is used up: an ammo crate has another.</summary>
    Fetch,
}

/// <summary>The original surface placement checks (PS2 natives 1315/1316, 0x43FAA0/0x43FE90).</summary>
public static class Ps2ModemRules
{
    public readonly record struct Placement(SBombTargetObjectiveTrigger Target, FVector Location, FRotator Rotation);

    public static bool Probe(SGadBomb gadget, out Placement placement)
    {
        int reason = Check(gadget, out placement, out SBombTargetObjectiveTrigger? target);
        if (target is not null) gadget.BombTrigger = target;
        if (reason < 0) return true;
        gadget.WhyCantUse = reason;
        return false;
    }

    /// <summary>The modem the pawn carries, or null.</summary>
    public static SGadBomb? Carried(SBasePawn pawn)
    {
        for (SGadget? g = pawn.MyGadget; g is not null; g = g.MyGadget)
            if (g is SGadBomb { bDeleteMe: false } modem) return PawnInventory.IsPs2Modem(modem) ? modem : null;
        return null;
    }

    /// <summary>He carries the modem's gadget and has put the modem on a wall or lost it: an ammo crate has another.</summary>
    public static bool IsSpent(SBasePawn? pawn) => pawn is SPawnAttaque { Health: > 0 } spy && Carried(spy) is { Charge: < 1 };

    /// <summary>
    /// The next step for a living spy with a modem at a target that can take one. Changes nothing, so the HUD
    /// may ask in every frame.
    /// </summary>
    public static Ps2ModemStep NextStep(SPawnAttaque spy)
    {
        if (spy is { bDeleteMe: false } && IsSpent(spy)) return HasCrate(spy.XLevel) && IsNearOpenTarget(spy) ? Ps2ModemStep.Fetch : Ps2ModemStep.None;
        if (spy is not { Health: > 0, bDeleteMe: false } || Carried(spy) is not { Charge: >= 1 } modem || !IsNearOpenTarget(spy))
            return Ps2ModemStep.None;
        if (!ReferenceEquals(spy.SelectedGadget, modem)) return Ps2ModemStep.Select;
        return Check(modem, out _, out _) switch
        {
            < 0 => Ps2ModemStep.Place,
            1 or 2 or 3 => Ps2ModemStep.FaceWall,
            // Another target's wall, a roll, or the pause after the last one: nothing to say.
            _ => Ps2ModemStep.None,
        };
    }

    /// <summary>The map has an ammo crate to take another modem from.</summary>
    internal static bool HasCrate(Level level)
    {
        foreach (SAmmoStock crate in level.AllActors<SAmmoStock>())
            if (!crate.bDeleteMe && !crate.bHidden) return true;
        return false;
    }

    private static bool IsNearOpenTarget(SBasePawn pawn)
    {
        foreach (SBombTargetObjectiveTrigger target in pawn.XLevel.AllActors<SBombTargetObjectiveTrigger>())
        {
            if (!target.bPS2Objective || target.bDeleteMe || !target.bActive || target.bLocked || target.Objective is { ObjectiveTaken: true }) continue;
            FVector d = pawn.Location - target.Location;
            float across = target.Ps2TargetRadius + Reach;
            if (d.X * d.X + d.Y * d.Y < across * across && MathF.Abs(d.Z) < target.Ps2TargetHeight + Reach && !HasModem(target)) return true;
        }

        return false;
    }

    // A client's copy of a modem does not name its target: it is known by where it hangs.
    private static bool HasModem(SBombTargetObjectiveTrigger target)
    {
        foreach (Ps2Modem modem in target.XLevel.AllActors<Ps2Modem>())
            if (!modem.bDeleteMe && (ReferenceEquals(modem.Target, target) || modem.Target is null && target.Ps2Contains(modem.Location))) return true;
        return false;
    }

    /// <summary>-1 when the modem can be placed, else why not (SGadget.WhyCantUse), with the target the wall belongs to.</summary>
    private static int Check(SGadBomb gadget, out Placement placement, out SBombTargetObjectiveTrigger? at)
    {
        placement = default;
        at = null;
        if (gadget.OwnerPawn is not { Health: > 0 } pawn || pawn.Physics != EPhysics.PHYS_Walking ||
            pawn.sAction is >= SBasePawn.SA_ROLLING and <= SBasePawn.SA_ROLL_LAND)
            return 6;
        if (gadget.Charge < 1 || gadget.Level.TimeSeconds - gadget.LastUsed < gadget.RefireRate)
            return 0;

        // The original uses the owner's view axes. OpenSCCT keeps the camera
        // pitch on the controller, whereas the upright pawn keeps its body yaw.
        FRotator view = pawn.Controller?.Rotation ?? pawn.Rotation;
        if (!Surface(pawn, pawn.Location, pawn.EyeHeight, view, out FCheckResult hit)) return 1;

        foreach (SBombTargetObjectiveTrigger target in gadget.XLevel.AllActors<SBombTargetObjectiveTrigger>())
        {
            if (!target.bPS2Objective || !target.Ps2Contains(hit.Location) ||
                (!target.bActive && target.Objective is not { ObjectiveTaken: true })) continue;
            at = target;
            if (target.bLocked) return 4;
            if (target.Objective is { ObjectiveTaken: true }) return 5;
            foreach (Ps2Modem modem in gadget.XLevel.AllActors<Ps2Modem>())
                if (!modem.bDeleteMe && ReferenceEquals(modem.Target, target)) return 4;
            if (!ConsoleVisible(pawn, target, hit.Location)) return 3;
            placement = new Placement(target, hit.Location, hit.Normal.Rotation());
            return -1;
        }
        return 2;
    }

    /// <summary>The length of the placement trace (uu). A spy this far outside a target can still reach it.</summary>
    internal const float Reach = 100f;

    /// <summary>The start of the placement trace of a pawn at <paramref name="at"/>.</summary>
    internal static FVector TraceStart(FVector at, float eyeHeight, FRotator view)
    {
        view.GetAxes(out _, out _, out FVector z);
        return at + z * (eyeHeight * .5f);
    }

    /// <summary>The world surface a modem goes on, seen along <paramref name="view"/> by a pawn that stands at <paramref name="at"/>.</summary>
    internal static bool Surface(SBasePawn pawn, FVector at, float eyeHeight, FRotator view, out FCheckResult hit)
    {
        FVector start = TraceStart(at, eyeHeight, view);
        return GadgetWorld.Line(pawn, start + view.Vector() * Reach, start, ETraceFlags.TRACE_AllColliding, out hit) &&
            GadgetWorld.IsWorldGeometry(hit.Actor);
    }

    /// <summary>The target's console has an open line to a modem at <paramref name="at"/>.</summary>
    internal static bool ConsoleVisible(SBasePawn pawn, SBombTargetObjectiveTrigger target, FVector at) =>
        target.Ps2Computer is { bDeleteMe: false } console &&
        (!GadgetWorld.Line(pawn, console.Location, at, (ETraceFlags)0x496, out FCheckResult sight) || ReferenceEquals(sight.Actor, console));

    public static bool TryPlace(SGadBomb gadget)
    {
        if (gadget.Role != ENetRole.ROLE_Authority || !Probe(gadget, out Placement p)) return false;
        var modem = new Ps2Modem
        {
            Target = p.Target, StaticMesh = p.Target.Ps2ModemMesh,
            ActiveSound = p.Target.Ps2ModemSound,
            DestroySound = p.Target.Ps2ModemDestroyedSound,
            DestroyedEmitter = p.Target.Ps2ModemDestroyedEmitter,
            SmokeTexture = p.Target.Ps2ModemSmokeTexture, FireTexture = p.Target.Ps2ModemFireTexture,
        };
        if (gadget.XLevel.SpawnActor(modem, p.Location, p.Rotation, gadget.OwnerPawn, gadget.OwnerPawn) is null) return false;
        gadget.LastUsed = gadget.Level.TimeSeconds;
        gadget.Charge--;
        return true;
    }
}
