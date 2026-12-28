using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Combat;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Provenance;
using CK = OpenScct.Game.Combat.K;

namespace OpenScct.Game.Equipment;

/// <summary>
/// The server's side of the gadget calls a remote owner sends (spec/combat/damage-pipeline.md, "Owner calls"). The
/// owner still aims and places, as in the original. The server checks that he has the gadget ready and a charge for it
/// and that he could act at the place he names. Then it runs the same code a local player's gadget runs.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "OpenSCCT server checks; the original applies owner calls as they arrive")]
internal static class OwnerGadgetCalls
{
    /// <summary>A mine (spec/equipment/mine-launcher.md, placing): his own launcher's mine, on a wall in arm's reach.</summary>
    public static void SpawnMine(SGadMultiMinesLauncher launcher, Pawn placer, ClassRef mine, FVector loc, FRotator rot)
    {
        if (launcher.OwnerPawn is not { } pawn || !ReferenceEquals(placer, pawn) || launcher.TypeOf(mine) is not { } type ||
            launcher.HasMostMines)
        {
            OwnerCallGuard.Refuse(launcher, OwnerCheck.GadgetState);
            return;
        }

        if (!InReach(pawn, loc, K.MineReach + K.MineWallOffset + K.OwnerReachSlack) || !OnSurface(launcher, loc, rot, null) ||
            StackedMine(launcher, loc) || !launcher.OppositeWallHolds(type, loc, rot))
        {
            OwnerCallGuard.Refuse(launcher, OwnerCheck.GadgetPlace);
            return;
        }

        if (launcher.TakeOwnerUse())
        {
            launcher.SpendOwnerUse();
            launcher.SpawnMine(mine, pawn, loc, rot);
        }
    }

    /// <summary>An alarm snare (spec/equipment/alarm-snare.md rule 3), shot from the drawn pistol.</summary>
    public static void SpawnNoiseEmitter(SGadNoiseEmitter snare, Pawn shooter, ClassRef emitter, FVector loc, FRotator rot, Actor? on)
    {
        if (snare.OwnerPawn is not { } pawn || !ReferenceEquals(shooter, pawn) || !Same(emitter, snare.NoiseEmitterClass) || !HasPistolOut(pawn))
        {
            OwnerCallGuard.Refuse(snare, OwnerCheck.GadgetState);
            return;
        }

        if (!InReach(pawn, Off(loc, rot), snare.MaxLaunchDist + K.OwnerReachSlack) || !OnSurface(snare, loc, rot, on))
        {
            OwnerCallGuard.Refuse(snare, OwnerCheck.GadgetPlace);
            return;
        }

        if (snare.TakeOwnerUse())
        {
            snare.SpendOwnerUse();
            snare.SpawnNoiseEmitter(emitter, pawn, loc, rot, on);
        }
    }

    /// <summary>A sticky cam (spec/equipment/sticky-cam.md rule 6), shot from the drawn pistol. True when it may be made.</summary>
    public static bool AllowStickyCam(SGadStickyCam gad, SBasePawn pawn, ClassRef cam, FVector loc, FRotator rot, ref int doses, Actor? on)
    {
        if (!Same(cam, gad.StickyCamClass) || !HasPistolOut(pawn))
        {
            return OwnerCallGuard.Refuse(gad, OwnerCheck.GadgetState);
        }

        if (!InReach(pawn, Off(loc, rot), gad.MaxLaunchDist + K.OwnerReachSlack) || !OnSurface(gad, loc, rot, on))
        {
            return OwnerCallGuard.Refuse(gad, OwnerCheck.GadgetPlace);
        }

        if (!gad.TakeOwnerUse())
        {
            return false;
        }

        // -1 means the class's doses. A cam that was picked up holds at most those.
        if (doses < -1 || doses > SStickyCam.DefaultDoses(cam))
        {
            OwnerCallGuard.Refuse(gad, OwnerCheck.GadgetState);
            doses = -1;
        }

        gad.SpendOwnerUse();
        return true;
    }

    /// <summary>A spy bullet (spec/equipment/spy-bullet.md rule 3): from the hand, along the direction he aimed.</summary>
    public static void ThrowBullet(SSpyBulletLauncher launcher, FVector origin, FVector end)
    {
        if (launcher.OwnerPawn is not { MyWeapon: SWeaponAttaque pistol } pawn || !HasPistolOut(pawn))
        {
            OwnerCallGuard.Refuse(launcher, OwnerCheck.GadgetState);
            return;
        }

        FVector way = (end - origin).SafeNormal();
        if (way.IsZero())
        {
            OwnerCallGuard.Refuse(launcher, OwnerCheck.GadgetPlace);
            return;
        }

        if (launcher.TakeOwnerUse())
        {
            origin = pistol.CheckedMuzzle(origin, OwnerCheck.GadgetMuzzle);
            launcher.ThrowBullet(origin, origin + way * K.SpyBulletRange);
        }
    }

    /// <summary>A charge handed to a mate (spec/objectives/interaction-system.md rule 14a): one, to a mate beside him.</summary>
    public static void Give(SPlayerController pc, SGadget gadget, SBasePawn? mate)
    {
        if (pc.SBPawn is not { Health: > 0 } me || !ReferenceEquals(gadget.OwnerPawn, me) || mate is not { Health: > 0, bDeleteMe: false } ||
            ReferenceEquals(mate, me) || mate.SPawnType != me.SPawnType || gadget.ChargeLeft < 1 ||
            !OwnerCallGuard.Met(me, mate, K.OwnerHandReach, -K.OwnerHandReach, K.OwnerHandReach))
        {
            OwnerCallGuard.Refuse(pc, OwnerCheck.Gift);
            return;
        }

        gadget.SpendOwnerUse();
        pc.AskServerGiveObjectToPawn(gadget, mate, 1);
    }

    /// <summary>
    /// True for a camera the pawn's calls may turn or switch: the one he looks through on the server, the one before it,
    /// or a cam he fired himself (his last turn can arrive after he left it).
    /// </summary>
    public static bool Uses(SBasePawn? pawn, Actor? camera) =>
        camera is not null && (ReferenceEquals(pawn?.UsedObject, camera) || ReferenceEquals(pawn?.PreviousUsedObject, camera) ||
        (camera is SStickyCam && pawn is not null && ReferenceEquals(camera.Owner, pawn)));

    /// <summary>The cloak's fade: a real spy, a fade no longer than any the game asks for.</summary>
    public static float GlassSeconds(float seconds) => SvmMath.Clamp(seconds, 0f, K.OwnerGlassLongest);

    private static bool HasPistolOut(SBasePawn pawn) => pawn.MyWeapon is SWeaponAttaque pistol ? pistol.HoldsPistol() : pawn.WeaponLoaded != 0;

    private static bool Same(ClassRef a, ClassRef b) =>
        string.Equals(a.Path, b.Path, System.StringComparison.OrdinalIgnoreCase);

    // A place on a surface can be a hair inside it. Sight is tested to a point just in front.
    private static FVector Off(FVector loc, FRotator rot) => loc + rot.Vector() * K.OwnerSurfaceLift;

    private static bool InReach(SBasePawn pawn, FVector loc, float reach)
    {
        float far = OwnerCallGuard.Reach(pawn, loc);
        if (far > reach || !OwnerCallGuard.Sees(pawn, loc))
        {
            return false;
        }

        if (reach < 1000f)
        {
            pawn.XLevel.GetService<IOwnerCallWatch>()?.Measured(OwnerCheck.GadgetPlace, far);
        }

        return true;
    }

    /// <summary>
    /// True when something carries a device placed here. A door, a lift or a prop may have moved on since the owner saw
    /// it, so a moving thing near the place is enough.
    /// </summary>
    private static bool OnSurface(Actor source, FVector loc, FRotator rot, Actor? on)
    {
        if (GadgetWorld.Collision(source) is null || (on is SBasicGamePlayObject { bDeleteMe: false } && FVector.Dist(on.Location, loc) < K.OwnerHandReach))
        {
            return true;
        }

        FVector back = rot.Vector();
        FVector start = Off(loc, rot);
        if (GadgetWorld.Line(source, loc - back * K.OwnerSurfaceDepth, start, SGadMultiMinesLauncher.PlaceTraceFlags, out _) ||
            GadgetWorld.Line(source, loc - back * K.OwnerSurfaceDepth, start, SGadStickyCam.StickTraceFlags, out _))
        {
            return true;
        }

        foreach (Actor a in source.XLevel.DynamicActors<Actor>())
        {
            if (a is Mover or SBasicGamePlayObject && !a.bDeleteMe && FVector.Dist(a.Location, loc) < K.OwnerHandReach)
            {
                return true;
            }
        }

        return false;
    }

    private static bool StackedMine(Actor source, FVector loc)
    {
        // On a slow link he can place a second mine before he sees the first. A third is no accident.
        int near = 0;
        foreach (SMines mine in source.XLevel.AllActors<SMines>())
        {
            if (!mine.bDeleteMe && FVector.DistSquared(mine.Location, loc) < K.OwnerMineSpacing * K.OwnerMineSpacing && ++near == 2)
            {
                return true;
            }
        }

        return false;
    }
}
