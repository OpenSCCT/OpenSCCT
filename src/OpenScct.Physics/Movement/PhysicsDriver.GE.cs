using System.Collections.Generic;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Physics.Collision;
using OpenScct.Physics.Traversal;
using OpenScct.Provenance;

namespace OpenScct.Physics.Movement;

public sealed partial class PhysicsDriver
{
    private const int AllGEKinds = 0x7F;

    private readonly List<GEHit> _geHits = new(32);

    // ---- GE element rules ------------------------------------------------------------------------------------

    /// <summary>
    /// The closest point of a GE's segment and its direction. LG, FENCE, HOH: horizontal unit of P1 - P2. LADDER, PIPE:
    /// toward the climber (P3 - P1). ZL: from the high end to the low one. POLE: up.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "GE element ClosestPoint (spec/native/physics-ge-queries.md Data)")]
    public static FVector GEClosestPoint(GERecord GE, FVector p, out FVector Dir)
    {
        System.ArgumentNullException.ThrowIfNull(GE);
        FVector c = GEIndex.ClosestPointOnSegment(GE.P0, GE.P1, p, out _);
        switch (GE.Kind)
        {
            case GEKind.LADDER or GEKind.PIPE:
                Dir = (GE.Points[2] - GE.P0).SafeNormal();
                break;
            case GEKind.ZL:
                Dir = (GE.P0.Z >= GE.P1.Z ? GE.P1 - GE.P0 : GE.P0 - GE.P1).SafeNormal();
                break;
            case GEKind.POLE:
                Dir = new FVector(0f, 0f, 1f);
                break;
            default:
                FVector d = GE.P0 - GE.P1;
                d.Z = 0f;
                Dir = d.SafeNormal();
                break;
        }

        return c;
    }

    /// <summary>True when an end of each is within 2 uu on every axis. Never for ladders and pipes.</summary>
    [Provenance(ProvenanceKind.Decoded, "GE element Connected (spec/native/physics-ge-queries.md Data)")]
    public static bool GEConnected(GERecord A, GERecord B)
    {
        System.ArgumentNullException.ThrowIfNull(A);
        System.ArgumentNullException.ThrowIfNull(B);
        if (A.Points.Length != 2 || B.Points.Length != 2)
        {
            return false;
        }

        return Near(A.P0, B.P0, K.GE.ConnectTolerance) || Near(A.P0, B.P1, K.GE.ConnectTolerance) ||
               Near(A.P1, B.P0, K.GE.ConnectTolerance) || Near(A.P1, B.P1, K.GE.ConnectTolerance);
    }

    /// <summary>Same kind and every point within 0.1 uu on every axis.</summary>
    [Provenance(ProvenanceKind.Decoded, "GE element Equals (spec/native/physics-ge-queries.md Data)")]
    public static bool GEEquals(GERecord A, GERecord B)
    {
        System.ArgumentNullException.ThrowIfNull(A);
        System.ArgumentNullException.ThrowIfNull(B);
        if (A.Kind != B.Kind || A.Points.Length != B.Points.Length)
        {
            return false;
        }

        for (int i = 0; i < A.Points.Length; i++)
        {
            if (!Near(A.Points[i], B.Points[i], K.GE.EqualTolerance))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Near(FVector a, FVector b, float tol) =>
        SvmMath.Abs(a.X - b.X) <= tol && SvmMath.Abs(a.Y - b.Y) <= tol && SvmMath.Abs(a.Z - b.Z) <= tol;

    private static bool DiffersXY(FVector a, FVector b, float tol) => SvmMath.Abs(a.X - b.X) > tol || SvmMath.Abs(a.Y - b.Y) > tol;

    // ---- zone points ---------------------------------------------------------------------------------------

    /// <summary>An offset in pawn space moved to world space with the full rotation.</summary>
    private static FVector ToWorld(Pawn p, FVector local)
    {
        p.Rotation.GetAxes(out FVector x, out FVector y, out FVector z);
        return p.Location + x * local.X + y * local.Y + z * local.Z;
    }

    private static FVector ToWorldYaw(Pawn p, FVector local)
    {
        new FRotator(0, p.Rotation.Yaw, 0).GetAxes(out FVector x, out FVector y, out FVector z);
        return p.Location + x * local.X + y * local.Y + z * local.Z;
    }

    private static FVector PrePivotChange(Pawn p, ISBasePawnPhysics sb) => p.PrePivot - sb.DefaultPrePivot;

    /// <summary>The arms zone point: Location + Rotation applied to (offset + PrePivot - Default.PrePivot).</summary>
    [Provenance(ProvenanceKind.Decoded, "Zone points (spec/native/physics-ge-queries.md Data)")]
    public static FVector ArmsZonePoint(Pawn Pawn, FVector Offset)
    {
        System.ArgumentNullException.ThrowIfNull(Pawn);
        return Pawn is ISBasePawnPhysics sb ? ToWorld(Pawn, Offset + PrePivotChange(Pawn, sb)) : ToWorld(Pawn, Offset);
    }

    /// <summary>The feet zone point: as the arms point, with the yaw only.</summary>
    public static FVector FeetZonePoint(Pawn Pawn, FVector Offset)
    {
        System.ArgumentNullException.ThrowIfNull(Pawn);
        return Pawn is ISBasePawnPhysics sb ? ToWorldYaw(Pawn, Offset + PrePivotChange(Pawn, sb)) : ToWorldYaw(Pawn, Offset);
    }

    /// <summary>Location.Z shifted to the standing equivalent: lowered by ZCDecal[ZoneConfig * 4].</summary>
    private static float StandingZ(Pawn p, ISBasePawnPhysics sb)
    {
        int index = sb.ZoneConfig * 4;
        float decal = sb.ZCDecal is { } table && (uint)index < (uint)table.Length ? table[index] : 0f;
        return p.Location.Z - decal;
    }

    /// <summary>Velocity in pawn space (X forward, Y right, Z up).</summary>
    private static FVector LocalVelocity(Pawn p)
    {
        p.Rotation.GetAxes(out FVector x, out FVector y, out FVector z);
        return new FVector(p.Velocity | x, p.Velocity | y, p.Velocity | z);
    }

    // ---- search --------------------------------------------------------------------------------------------

    /// <summary>The active GEs closer than <paramref name="radius"/>, in GE list order.</summary>
    [UcNative("ULevel::GetGEInBox", Editor = 0x1111fc00)]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rule 1 (box query, then Distance below the radius)")]
    [Provenance(ProvenanceKind.Estimated, "Candidates come in GE list order, not the stored k-d tree order. This decides exact distance ties, and which pipe or cable FindArmsGE takes as Second where the first one found counts")]
    private List<GEHit> SearchGEs(Pawn p, FVector center, float radius)
    {
        SearchGEs(GEs, center, radius, p.Level.GEActivationMask, _geHits);
        return _geHits;
    }

    private static void SearchGEs(GEIndex index, FVector center, float radius, byte mask, List<GEHit> hits)
    {
        index.QuerySphere(center, radius, AllGEKinds, mask, hits);
        for (int i = hits.Count - 1; i >= 0; i--)
        {
            if (hits[i].Distance >= radius)
            {
                hits.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// The nearest GE in the current arms zone (on a pipe or a bar that kind comes first) and the nearest other one that
    /// chains with it. For a bar or a ledge the first pipe found is the second one. False when nothing is in range.
    /// </summary>
    [UcNative("ASBasePawn::FindArmsGE", Exe = 0x10ac90a0, Editor = 0x11204510)]
    [PortOf("eng:ASBasePawn::FindArmsGE", Spec = "spec/native/physics-ge-queries.md#2-findarmsgeout-best-out-second-pawn-method")]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rule 2 (game 0x10ac90a0)")]
    public bool FindArmsGE(Pawn Pawn, out GERecord? Best, out GERecord? Second)
    {
        NotNull(Pawn);
        Best = null;
        Second = null;
        return Pawn is ISBasePawnPhysics sb && FindArmsGE(Pawn, sb.m_CurrentArmsZone, sb.m_CurrentArmsRadius, out Best, out Second);
    }

    /// <summary>FindArmsGE with another zone offset and radius.</summary>
    public bool FindArmsGE(Pawn Pawn, FVector ZoneOffset, float Radius, out GERecord? Best, out GERecord? Second)
    {
        NotNull(Pawn);
        Best = null;
        Second = null;
        if (Radius == 0f)
        {
            return false;
        }

        List<GEHit> hits = SearchGEs(Pawn, ArmsZonePoint(Pawn, ZoneOffset), Radius);
        GEKind prefer = Pawn.Physics switch
        {
            EPhysics.PHYS_OnPipe => GEKind.PIPE,
            EPhysics.PHYS_OnPipeH => GEKind.HOH,
            _ => 0,
        };
        return SelectArmsGE(hits, prefer, out Best, out Second);
    }

    private static bool SelectArmsGE(List<GEHit> hits, GEKind prefer, out GERecord? Best, out GERecord? Second)
    {
        Best = Second = null;
        int best = -1;
        if (prefer != 0)
        {
            best = Nearest(hits, prefer);
        }

        if (best < 0)
        {
            best = Nearest(hits, 0);
        }

        if (best < 0)
        {
            return false;
        }

        GERecord b = hits[best].GE;
        Best = b;
        float nearest = float.MaxValue;
        for (int i = 0; i < hits.Count; i++)
        {
            if (i == best)
            {
                continue;
            }

            GERecord c = hits[i].GE;
            if ((b.Kind == GEKind.HOH && c.Kind is GEKind.ZL or GEKind.PIPE) || (b.Kind == GEKind.LG && c.Kind == GEKind.PIPE))
            {
                Second = c;
                break;
            }

            bool chains = b.Kind == GEKind.PIPE ? c.Kind is GEKind.HOH or GEKind.ZL or GEKind.LG or GEKind.PIPE : c.Kind == b.Kind && GEConnected(b, c);
            if (chains && hits[i].Distance < nearest)
            {
                Second = c;
                nearest = hits[i].Distance;
            }
        }

        return true;
    }

    private static int Nearest(List<GEHit> hits, GEKind kind)
    {
        int best = -1;
        for (int i = 0; i < hits.Count; i++)
        {
            if ((kind == 0 || hits[i].GE.Kind == kind) && (best < 0 || hits[i].Distance < hits[best].Distance))
            {
                best = i;
            }
        }

        return best;
    }

    // ---- CheckArmsZone -------------------------------------------------------------------------------------

    /// <summary>Sets ZipP1 and ZipP2 from the best GE (not for POLE and FENCE) and runs its arm test.</summary>
    [UcNative("ASPlayerController::execCheckArmsZone", Exe = 0x10aa54d0, Editor = 0x111f2330)]
    [PortOf("nat:SBase.SPlayerController.CheckArmsZone", Spec = "spec/native/physics-ge-queries.md#3-checkarmszone")]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rules 3 to 5")]
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: a ledge behind a nearer GE (HiddenLedge)")]
    public void CheckArmsZone(Pawn Pawn)
    {
        NotNull(Pawn);
        if (Pawn is not ISBasePawnPhysics sb || Pawn.Controller is not ISPlayerControllerPhysics pc ||
            !FindArmsGE(Pawn, out GERecord? best, out _) || best is null)
        {
            return;
        }

        bool taken = false;
        if (best.Kind is not (GEKind.POLE or GEKind.FENCE))
        {
            sb.ZipP1 = best.P0;
            sb.ZipP2 = best.P1;
        }

        EPhysics previousPhysics = Pawn.Physics;
        FVector z = ArmsZonePoint(Pawn, sb.m_CurrentArmsZone);
        switch (best.Kind)
        {
            case GEKind.HOH:
                taken = CheckHOHArms(Pawn, sb, pc, best, z);
                break;
            case GEKind.LG:
                taken = CheckLedgeArms(Pawn, sb, pc, best);
                break;
            case GEKind.LADDER:
                taken = CheckLadderArms(Pawn, sb, pc, best, z);
                break;
            case GEKind.PIPE:
                taken = CheckPipeArms(Pawn, sb, pc, best, z);
                break;
            case GEKind.ZL:
                taken = CheckZipArms(Pawn, sb, pc, best, z);
                break;
        }

        if (!taken && HiddenLedge(Pawn, sb, best) is { } ledge)
        {
            best = ledge;
            sb.ZipP1 = ledge.P0;
            sb.ZipP2 = ledge.P1;
            pc.eventLedge();
        }

        AttachMovingGE(Pawn, best, previousPhysics);
    }

    private readonly List<GEHit> _hiddenHits = [], _besideHits = [];

    /// <summary>
    /// The nearest ledge the pawn can hang from while a nearer GE cannot be taken. OpenSCCT: the original tests only the
    /// nearest GE, so a pipe or another ledge beside the pawn hides the ledge in front.
    /// </summary>
    private GERecord? HiddenLedge(Pawn p, ISBasePawnPhysics sb, GERecord nearer)
    {
        if (p.Physics == EPhysics.PHYS_Walking) return null;
        FVector fwd = p.Rotation.Vector(), q = p.Location + new FVector(0f, 0f, sb.m_LedgeGrabArmsZone.Z);
        SearchGEs(GEs, ArmsZonePoint(p, sb.m_CurrentArmsZone), sb.m_CurrentArmsRadius, p.Level.GEActivationMask, _hiddenHits);
        GERecord? ledge = null;
        float nearest = float.MaxValue;
        foreach (GEHit found in _hiddenHits)
        {
            if (found.GE.Kind != GEKind.LG || ReferenceEquals(found.GE, nearer) || found.Distance >= nearest) continue;
            FVector c = GEClosestPoint(found.GE, q, out FVector dir), n = LedgeNormal(dir, fwd);
            if ((fwd | n) >= K.GE.GrabFacing || !LedgeHangAllowed(p, sb, found.GE, c, n, K.GE.LedgeWindowLow, K.GE.LedgeWindowHigh, out FVector from, out FVector hang) ||
                !HangClear(p, from, hang) || !BetweenTwoHolds(p, sb, found.GE, c, hang)) continue;
            ledge = found.GE;
            nearest = found.Distance;
        }

        return ledge;
    }

    /// <summary>
    /// Whether a place on a ledge lies between two that the original lets the pawn take, with room to shimmy there. One
    /// is on this ledge. The other may be on the ledge beyond its end, in line. OpenSCCT takes such a place where the
    /// original refuses it. It leads nowhere new. A round climber's maps have their own joints.
    /// </summary>
    private bool BetweenTwoHolds(Pawn p, ISBasePawnPhysics sb, GERecord ge, FVector c, FVector hang)
    {
        if (GEs.RoundClimber) return false;
        FVector along = (ge.P1 - ge.P0).SafeNormal();
        return HoldBeside(p, sb, ge, c, hang, along) is { } one && HoldBeside(p, sb, ge, c, hang, -along) is { } other &&
            (ReferenceEquals(one, ge) || ReferenceEquals(other, ge));
    }

    private GERecord? HoldBeside(Pawn p, ISBasePawnPhysics sb, GERecord ge, FVector c, FVector hang, FVector way)
    {
        FVector zone = ArmsZonePoint(p, sb.m_CurrentArmsZone);
        for (float aside = HoldBesideStep; aside <= HoldBesideReach; aside += HoldBesideStep)
        {
            FVector by = way * aside, at = c + by, there = hang + by;
            SearchGEs(GEs, zone + by, sb.m_CurrentArmsRadius, p.Level.GEActivationMask, _besideHits);
            int first = Nearest(_besideHits, 0);
            if (first < 0 || _besideHits[first].GE is not { Kind: GEKind.LG } ledge) continue;
            if (!ReferenceEquals(ledge, ge) && InsideSegment(at, ge.P0, ge.P1)) continue;
            if (FVector.Dist(GEIndex.ClosestPointOnSegment(ledge.P0, ledge.P1, at, out _), at) > K.Traversal.LedgeSharedEnd) continue;
            if (SvmMath.Min(FVector.Dist(at, ledge.P0), FVector.Dist(at, ledge.P1)) < K.GE.LedgeEndMargin) continue;
            // A trace that starts inside a wall and hardly moves misses it, so ask for the place itself.
            if (HangClear(p, hang, there) && !Collision.PointCheck(out _, p, there, K.LedgeClearanceExtent, K.Flags.Clearance)) return ledge;
        }

        return null;
    }

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: how far along the ledge to look for a hold the original allows")]
    private const float HoldBesideReach = 120f, HoldBesideStep = 12f;

    /// <summary>The modes in which a pawn holds a GE, or moves onto or off one, and rides its mover.</summary>
    internal static bool HoldsGE(EPhysics physics) => physics is EPhysics.PHYS_Ledge or EPhysics.PHYS_RootMotion or
        EPhysics.PHYS_Repositionnal or EPhysics.PHYS_OnPipe or EPhysics.PHYS_OnLadder or EPhysics.PHYS_OnPipeH or EPhysics.PHYS_Linear;

    /// <summary>How far ZipP1 and ZipP2 may each be from the points of the moving GE they name (uu).</summary>
    private const float CarrierSlack = 128f;

    /// <summary>How far a pawn may be from the GE it holds (uu). A ledge hang is 123 from its ledge.</summary>
    private const float CarrierHoldReach = 256f;

    /// <summary>How far a mover may differ between client and server (uu): 0.8 s of MoonD's monorail.</summary>
    private const float ClientCarrierReach = 600f;

    /// <summary>Bases the pawn on the GE's mover when the arms or feet test just put it there.</summary>
    private void AttachMovingGE(Pawn pawn, GERecord ge, EPhysics previous)
    {
        if (GEs.OwnerOf(ge) is not { } owner || pawn.Physics == previous || !HoldsGE(pawn.Physics)) return;
        GetState(pawn).TraversalBase = owner;
        pawn.SetBase(owner);
    }

    /// <summary>
    /// OpenSCCT: finds the mover of a held GE when the arms and feet tests did not see the grab: a ledge change, or the
    /// server's copy of a client's pawn. ZipP1 and ZipP2 name the GE. On the server they come from the client's copy of
    /// the mover, so <see cref="PawnPhysicsState.ClientFrame"/> and the pawn's place on it pick the GE.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "Ours: no GE of the original moves")]
    private void BindMovingTraversal(Pawn pawn)
    {
        if (!GEs.HasMoving || !HoldsGE(pawn.Physics) || pawn is not ISBasePawnPhysics sb) return;
        PawnPhysicsState state = GetState(pawn);
        if (state.TraversalBase is not null) return;
        GERecord? ge;
        if (state.ClientFrameTold)
        {
            if (state.ClientFrame is not { bDeleteMe: false } frame) return;
            ge = GEs.MovingMatch(sb.ZipP1, sb.ZipP2, frame, pawn.Location, ClientCarrierReach);
        }
        else
        {
            ge = GEs.MovingNear(sb.ZipP1, sb.ZipP2, CarrierSlack);
        }

        if (ge is null || GEs.OwnerOf(ge) is not { } owner ||
            (GEIndex.ClosestPointOnSegment(ge.P0, ge.P1, pawn.Location, out _) - pawn.Location).SizeSquared() > CarrierHoldReach * CarrierHoldReach) return;
        FVector shift = (ge.P0 + ge.P1) * 0.5f - (sb.ZipP1 + sb.ZipP2) * 0.5f;
        PutOnGE(sb, ge);
        // Move what was worked out from the old points too. A client's pawn already has its place on the mover.
        if (!shift.IsZero())
        {
            if (!sb.vVandammePos.IsZero()) sb.vVandammePos += shift;
            if (!state.ClientFrameTold)
            {
                pawn.vLocationBeforeRM += shift;
                MoveActor(pawn, shift, pawn.Rotation, out _, Ignore: owner);
            }
        }

        state.TraversalBase = owner;
        pawn.SetBase(owner);
    }

    /// <summary>
    /// Server: bases a client's pawn on the mover of its GE. Call it after a move and its reliable calls, before the
    /// acknowledgement: a hold acknowledged without its base corrects the client off the mover.
    /// </summary>
    public void BindHeldGE(Pawn Pawn)
    {
        NotNull(Pawn);
        BindMovingTraversal(Pawn);
    }

    /// <summary>Sets ZipP1 and ZipP2, and an equal pending pair, to the GE's points in the order they had.</summary>
    private static void PutOnGE(ISBasePawnPhysics sb, GERecord ge)
    {
        bool pending = sb.NewZipP1 == sb.ZipP1 && sb.NewZipP2 == sb.ZipP2;
        bool reversed = ((sb.ZipP2 - sb.ZipP1) | (ge.P1 - ge.P0)) < 0f;
        sb.ZipP1 = reversed ? ge.P1 : ge.P0;
        sb.ZipP2 = reversed ? ge.P0 : ge.P1;
        if (pending)
        {
            sb.NewZipP1 = sb.ZipP1;
            sb.NewZipP2 = sb.ZipP2;
        }
    }

    /// <summary>
    /// Server, before a client's move is applied: the mover it is relative to, or null for world positions. From then
    /// on only that mover can tie the pawn to a moving GE.
    /// </summary>
    public void SetClientFrame(Pawn Pawn, Actor? Frame)
    {
        NotNull(Pawn);
        PawnPhysicsState state = GetState(Pawn);
        state.ClientFrameTold = true;
        state.ClientFrame = Frame;
    }

    /// <summary>
    /// Server: turns two GE points a client sent into this machine's points when they match a GE on a mover. Otherwise
    /// leaves them alone and returns false.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "Ours: the original sends world points and has no moving GE")]
    public bool ClientGEPoints(Pawn Pawn, ref FVector P1, ref FVector P2)
    {
        NotNull(Pawn);
        if (!GEs.HasMoving || GEs.IsStaticGE(P1, P2, 1f)) return false;
        PawnPhysicsState state = GetState(Pawn);
        Actor? frame = state.TraversalBase ?? state.ClientFrame;
        if (GEs.MovingMatch(P1, P2, frame is { bDeleteMe: false } ? frame : null, Pawn.Location, ClientCarrierReach) is not { } ge) return false;
        bool reversed = ((P2 - P1) | (ge.P1 - ge.P0)) < 0f;
        P1 = reversed ? ge.P1 : ge.P0;
        P2 = reversed ? ge.P0 : ge.P1;
        return true;
    }

    /// <summary>The horizontal wall normal of a ledge, pointing from the wall to the pawn.</summary>
    private static FVector LedgeNormal(FVector dir, FVector fwd)
    {
        var n = new FVector(dir.Y, -dir.X, 0f);
        return (fwd | n) > 0f ? -n : n;
    }

    /// <summary>
    /// The LG arm test. Walking: the auto feet ledge, 40 to 64 above the feet. Otherwise the waist ledge (standing room
    /// first, then crouched), then the hang. Reloaded (<see cref="ReloadedLedgeTest"/>) has no auto feet ledge, a waist
    /// window from 24 below to 23 above (stock 18 and 22) and a hang window from 20 below in s_WallJumpSalto (stock 5).
    /// </summary>
    [UcNative("ASPlayerController::CheckLedgeArms", Exe = 0x10aa4420, Editor = 0x111e95d0)]
    [PortOf("eng:ASPlayerController::CheckLedgeArms", Spec = "spec/native/physics-ge-queries.md#4-checkledgearmsge-second-ledge-waistledge-autofeetledge")]
    [PortOf("rl:SBase.ASPlayerController.CheckLedgeArms", Spec = "spec/movement/ledge.md#reloaded-ledge-assist")]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rule 4; ANSWERS-physics 11, 26")]
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core start-up 0x1001c350: jump at game 0x10aa470b to the no-grab exit (no AutoFeetLedge); doubles 0x10c10ff8 18 -> 24 and 0x10c10ff0 22 -> 23; 0x10aa4e8b reads 0x10360ed8, set by 0x1001c2a0 to 20 in s_WallJumpSalto, else 5")]
    private bool CheckLedgeArms(Pawn p, ISBasePawnPhysics sb, ISPlayerControllerPhysics pc, GERecord ge)
    {
        FVector loc = p.Location;
        FVector q = loc + new FVector(0f, 0f, sb.m_LedgeGrabArmsZone.Z);
        FVector c = GEClosestPoint(ge, q, out FVector dir);
        FVector fwd = p.Rotation.Vector();
        if ((fwd | (c - loc).SafeNormal()) <= 0f || (p.bIsCrouched && p.Physics == EPhysics.PHYS_Walking))
        {
            return false;
        }

        FVector n = LedgeNormal(dir, fwd);
        float r = p.CollisionRadius;
        float h = p.CollisionHeight;
        float off = r + K.GE.WallGap;
        FVector localV = LocalVelocity(p);
        FVector box = K.LedgeClearanceExtent;
        bool facing = (fwd | n) < K.GE.GrabFacing;
        bool waist = false;
        FVector waistFrom = default;
        float waistRaise = 0f;
        if (p.Physics == EPhysics.PHYS_Walking)
        {
            if (ReloadedLedgeTest)
            {
                return false;
            }

            float top = c.Z + h;
            float dx = c.X + off * n.X - loc.X;
            float dy = c.Y + off * n.Y - loc.Y;
            float above = top - loc.Z;
            if (facing && loc.Z > top - K.GE.AutoFeetHigh && loc.Z < top - K.GE.AutoFeetLow && localV.X > K.GE.AutoFeetMinSpeed &&
                dx * dx + dy * dy < above * above * K.GE.AutoFeetDistFactor)
            {
                var up = new FVector(loc.X, loc.Y, top + K.GE.AutoFeetTopMargin);
                if (Clear(p, loc, up, box) && Clear(p, up, up - n * K.GE.FeetOver, box))
                {
                    pc.eventAutoFeetLedge();
                    return true;
                }
            }

            return false;
        }

        // Waist ledge.
        var hp = new FVector(c.X + off * n.X, c.Y + off * n.Y, c.Z - K.GE.WaistDown);
        float lz = StandingZ(p, sb);
        float wx = hp.X - loc.X;
        float wy = hp.Y - loc.Y;
        float waistLow = ReloadedLedgeTest ? K.GE.WaistWindowLowReloaded : K.GE.WaistWindowLow;
        float waistHigh = ReloadedLedgeTest ? K.GE.WaistWindowHighReloaded : K.GE.WaistWindowHigh;
        bool slow = p.Velocity.Z > K.GE.WaistMinVelocityZ && p.Velocity.Z < K.GE.WaistMaxVelocityZ;
        if (!slow && LandsBeforeALedge(p, fwd, hp.Z))
        {
            slow = true;
            waistHigh = K.GE.RoundLandingHigh;
        }

        if (facing && slow && lz > hp.Z + waistLow &&
            lz < hp.Z + waistHigh && localV.X > K.GE.MinForwardSpeed && wx * wx + wy * wy < K.GE.WaistDistSq && !pc.bTestBackFeetGrab)
        {
            var l = new FVector(loc.X, loc.Y, lz);
            float floorRaise = WaistLedgeHoldTarget(p, new FVector(loc.X, loc.Y, hp.Z)).Z - hp.Z;
            var standUp = new FVector(l.X, l.Y, hp.Z + floorRaise + K.GE.WaistUp);
            if (Clear(p, l, standUp, box) && Clear(p, standUp, standUp - n * K.GE.WaistOver, box))
            {
                pc.eventWaistLedge(true);
                return true;
            }

            if (WaistClearCrouched(p, l, floorRaise, n, round: false))
            {
                pc.eventWaistLedge(false);
                return true;
            }

            (waist, waistFrom, waistRaise) = (true, l, floorRaise);
        }

        // Hang.
        float hangLow = ReloadedLedgeTest && pc.bInWallJumpSalto ? K.GE.LedgeWindowLowSalto : K.GE.LedgeWindowLow;
        bool hangs = LedgeHangAllowed(p, sb, ge, c, n, hangLow, K.GE.LedgeWindowHigh, out FVector from, out FVector hang);
        if (hangs && HangClear(p, from, hang))
        {
            pc.eventLedge();
            return true;
        }

        if (!GEs.RoundClimber)
        {
            return false;
        }

        // The box fits neither way: try the round body, first over the ledge and then below it.
        if (waist && WaistClearCrouched(p, waistFrom, waistRaise, n, round: true))
        {
            pc.eventWaistLedge(false);
            return true;
        }

        if (hangs && Clear(p, from, hang, box, round: true) && Clear(p, hang, hang + new FVector(0f, 0f, K.LedgeClearanceRaise), box, round: true))
        {
            pc.eventLedge();
            return true;
        }

        return false;
    }

    /// <summary>
    /// OpenSCCT, round climber: coming down from a jump on the spot, pushing forward, over a floor that stays above the
    /// waist hold. The pawn passes the hold too fast both ways, so a sill of about 92 needs this to be climbed.
    /// </summary>
    private bool LandsBeforeALedge(Pawn p, FVector fwd, float holdZ) =>
        GEs.RoundClimber && p.Velocity.Z <= K.GE.WaistMinVelocityZ && p.Velocity.Z > K.GE.RoundLandingMinVelocityZ &&
        (p.Acceleration | fwd) > 0f && WaistLedgeHoldTarget(p, new FVector(p.Location.X, p.Location.Y, holdZ)).Z > holdZ + K.GE.RoundLandingFloor;

    /// <summary>Room for a crouched body at a waist ledge: up from a standing location, then over the ledge.</summary>
    private bool WaistClearCrouched(Pawn p, FVector from, float raise, FVector n, bool round)
    {
        FVector box = K.LedgeClearanceExtent;
        var crouchBox = new FVector(box.X, box.Y, p.CrouchHeight);
        var start = new FVector(from.X, from.Y, from.Z - (p.CollisionHeight - p.CrouchHeight));
        FVector up = start + new FVector(0f, 0f, raise + K.GE.WaistUpCrouched);
        // The narrower radius passes a frame that sticks out over its ledge.
        bool rises = round ? Collision.RoundClear(p, start, up, K.GE.RoundUpRadius, p.CrouchHeight, K.Flags.Clearance, out _) : Clear(p, start, up, crouchBox);
        return rises && Clear(p, up, up - n * K.GE.WaistOverCrouched, crouchBox, round: round);
    }

    /// <summary>Whether the body fits at the hang spot and on the way to it.</summary>
    private bool HangClear(Pawn p, FVector from, FVector hang) =>
        Clear(p, from, hang, K.LedgeClearanceExtent) && Clear(p, hang, hang + new FVector(0f, 0f, K.LedgeClearanceRaise), K.LedgeClearanceExtent);

    /// <summary>The hang rules before the clearance traces. Gives the trace start and the hang spot.</summary>
    private bool LedgeHangAllowed(Pawn p, ISBasePawnPhysics sb, GERecord ge, FVector c, FVector n, float windowLow, float windowHigh,
        out FVector from, out FVector hang)
    {
        FVector loc = p.Location;
        FVector nh = new FVector(n.X, n.Y, 0f).SafeNormal();
        hang = new FVector(c.X + sb.m_LedgeGrabArmsZone.X * nh.X, c.Y + sb.m_LedgeGrabArmsZone.X * nh.Y, c.Z - sb.m_LedgeGrabArmsZone.Z);
        float refZ = loc.Z + p.CollisionHeight - K.StandingCollisionHeight;
        from = new FVector(loc.X, loc.Y, refZ);
        float hx = hang.X - loc.X;
        float hy = hang.Y - loc.Y;
        return p.Velocity.Z > K.GE.LedgeMinVelocityZ && refZ > hang.Z + windowLow &&
               refZ < hang.Z + windowHigh && hx * hx + hy * hy < K.GE.LedgeDistSq &&
            (SvmMath.Min(FVector.Dist(c, ge.P0), FVector.Dist(c, ge.P1)) >= K.GE.LedgeEndMargin || BetweenTwoHolds(p, sb, ge, c, hang));
    }

    /// <summary>A clearance box trace (flags 0x2df) that hits nothing.</summary>
    private bool Clear(Pawn p, FVector from, FVector to, FVector extent, ETraceFlags flags = K.Flags.Clearance, bool round = false) =>
        HasRoom(Collision, p, from, to, extent, flags, round);

    /// <summary>
    /// A clearance trace that hits nothing. With <paramref name="round"/> a capsule may pass where the box does not.
    /// OpenSCCT: Double Agent tests room with a capsule (online game 0x10bdfca0, sweep 0x109f06c0; SpyCrouchPill in the
    /// LevelInfo defaults, radius 35). Its windows and vents are cut for it. Only for a round climber
    /// (<see cref="GEIndex.RoundClimber"/>), after a whole box test fails.
    /// </summary>
    private static bool HasRoom(ICollisionWorld world, Pawn p, FVector from, FVector to, FVector extent, ETraceFlags flags, bool round) =>
        !world.LineCheck(out _, p, to, from, extent, flags) ||
        round && extent.X == extent.Y && extent.Z > extent.X && world.RoundClear(p, from, to, extent.X, extent.Z, flags, out _);

    /// <summary>The HOH arm test: in the air, still rising, away from the bar's ends, hands at most 40 below.</summary>
    [UcNative("ASPlayerController::CheckHOHArms", Exe = 0x10aa8f90, Editor = 0x111ed7a0)]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rule 5 (CheckHOHArms)")]
    private static bool CheckHOHArms(Pawn p, ISBasePawnPhysics sb, ISPlayerControllerPhysics pc, GERecord ge, FVector z)
    {
        if (p.Physics != EPhysics.PHYS_Falling)
        {
            return false;
        }

        FVector c = GEClosestPoint(ge, z, out FVector dir);
        if ((dir | p.Rotation.Vector()) < 0f)
        {
            dir = -dir;
        }

        float hz = c.Z - (sb.m_HandOverHandArmsZone.Z + PrePivotChange(p, sb).Z);
        FVector loc = p.Location;
        float dx = loc.X - c.X;
        float dy = loc.Y - c.Y;
        if ((ge.P0 - c).Size2D() > K.GE.HohEndMargin && (ge.P1 - c).Size2D() > K.GE.HohEndMargin && hz - K.GE.HohHeightMargin < loc.Z &&
            p.Velocity.Z > 0f && p.Velocity.Z < K.GE.HohMaxVelocityZ && dx * dx + dy * dy < K.GE.HohDistSq)
        {
            sb.m_geoNormal = dir;
            pc.eventHandOverHand();
            return true;
        }

        return false;
    }

    /// <summary>The ladder arm test: from either side, facing it and pushing (or flying) toward it.</summary>
    [UcNative("ASPlayerController::CheckLadderArms", Exe = 0x10aa7650, Editor = 0x111ec210)]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rule 5 (CheckLadderArms)")]
    private static bool CheckLadderArms(Pawn p, ISBasePawnPhysics sb, ISPlayerControllerPhysics pc, GERecord ge, FVector z)
    {
        GEClosestPoint(ge, z, out FVector n);
        sb.m_geoNormal = n;
        FVector loc = p.Location;
        FVector bottom = ge.P0;
        FVector top = ge.P1;
        if (top.Z <= loc.Z + p.CollisionHeight)
        {
            return false;
        }

        FVector fwd = p.Rotation.Vector();
        FVector acc = p.Acceleration.SafeNormal();
        FVector vel = new FVector(p.Velocity.X, p.Velocity.Y, 0f).SafeNormal();
        bool airborne = p.Physics is EPhysics.PHYS_Falling or EPhysics.PHYS_RootMotion;
        for (int side = 0; side < 2; side++)
        {
            float sgn = side == 0 ? 1f : -1f;
            var spot = new FVector(bottom.X + sgn * K.GE.LadderSpot * n.X, bottom.Y + sgn * K.GE.LadderSpot * n.Y, loc.Z);
            if ((spot - loc).Size2D() >= K.GE.LadderSpotRadius)
            {
                continue;
            }

            float nf = sgn * (n | fwd);
            if ((nf < -K.GE.LadderFacing && sgn * (n | acc) < -K.GE.LadderFacing) ||
                (airborne && sgn * (n | vel) < -K.GE.LadderFacing && nf < -K.GE.LadderFacingAir))
            {
                // A rejected ladder query must not undo the walking crouch request every frame.
                if (p.bIsCrouched && !sb.UnCrouch(true))
                {
                    return false;
                }

                pc.eventNarrowLadder();
                return true;
            }
        }

        return false;
    }

    /// <summary>The pipe arm test: enough pipe above and below, facing and pushing toward it.</summary>
    [UcNative("ASPlayerController::CheckPipeArms", Exe = 0x10aa7360, Editor = 0x111ebf10)]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rule 5 (CheckPipeArms)")]
    private bool CheckPipeArms(Pawn p, ISBasePawnPhysics sb, ISPlayerControllerPhysics pc, GERecord ge, FVector z)
    {
        GEClosestPoint(ge, z, out FVector n);
        FVector loc = p.Location;
        FVector bottom = ge.P0;
        FVector top = ge.P1;
        float crouchLift = p.bIsCrouched ? K.StandingCollisionHeight - p.CollisionHeight : 0f;
        // Double Agent's poles may start a step above the floor (Motorway 90 GE543: 14).
        float under = GEs.RoundClimber ? K.GE.PipeMinUnderRound : K.GE.PipeMinAbove;
        if (top.Z - loc.Z < K.GE.PipeMinAbove || loc.Z + crouchLift - bottom.Z < under)
        {
            return false;
        }

        // Double Agent's poles can be taken from any side (see TurnRoundPipe). The map's own side comes first.
        FVector side = (loc - bottom) with { Z = 0f };
        if (GEs.RoundClimber && (side - n * K.GE.PipeSpot).Size2D() >= K.GE.PipeSpotRadius && side.Size() > K.GE.PipeSpotRadius)
        {
            n = side.SafeNormal();
        }

        sb.m_geoNormal = n;
        var spot = new FVector(bottom.X + K.GE.PipeSpot * n.X, bottom.Y + K.GE.PipeSpot * n.Y, loc.Z);
        FVector fwd = p.Rotation.Vector();
        if ((spot - loc).Size2D() < K.GE.PipeSpotRadius && (n | fwd) < K.GE.GrabFacing &&
            ((n | p.Acceleration.SafeNormal()) < K.GE.GrabFacing || p.Physics == EPhysics.PHYS_RootMotion))
        {
            FVector end = bottom + n * sb.m_PipeArmsZone.X + new FVector(0f, 0f, p.CollisionHeight + K.GE.PipeHandsAbove);
            pc.eventPipe(end, Mask4((-n).Rotation()));
            return true;
        }

        return false;
    }

    /// <summary>The zip arm test: falling at a moderate speed with the hang point inside the zip zone.</summary>
    [UcNative("ASPlayerController::CheckZipArms", Exe = 0x10aa7140, Editor = 0x111ebcd0)]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rule 5 (CheckZipArms)")]
    private static bool CheckZipArms(Pawn p, ISBasePawnPhysics sb, ISPlayerControllerPhysics pc, GERecord ge, FVector z)
    {
        FVector c = GEClosestPoint(ge, z, out FVector dir);
        FVector hang = c - new FVector(0f, 0f, sb.m_ZipLineArmsZone.Z);
        float r = sb.m_ZipLineArmsRadius;
        if (p.Physics == EPhysics.PHYS_Falling && p.Velocity.Z > K.GE.ZipMinVelocityZ && p.Velocity.Z < K.GE.ZipMaxVelocityZ &&
            (hang - p.Location).SizeSquared() < r * r)
        {
            sb.m_geoNormal = dir;
            pc.eventZipLine(hang, Mask4(new FVector(dir.X, dir.Y, 0f).SafeNormal().Rotation()));
            return true;
        }

        return false;
    }

    /// <summary>The fence top test while climbing: top below the arms zone, with room over it.</summary>
    [UcNative("ASPlayerController::CheckFenceTopArms", Exe = 0x10aa4ff0, Editor = 0x111ea1e0)]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rule 5 (CheckFenceTopArms)")]
    private bool CheckFenceTopArms(Pawn p, ISBasePawnPhysics sb, ISPlayerControllerPhysics pc, GERecord ge)
    {
        FVector z = ArmsZonePoint(p, sb.m_CurrentArmsZone);
        FVector c = GEClosestPoint(ge, z, out FVector dir);
        FVector n = LedgeNormal(dir, p.Rotation.Vector());
        if (c.Z >= z.Z)
        {
            return false;
        }

        if (FenceOver(p, n) == 0f)
        {
            return false;
        }

        FVector zone = sb.m_CurrentArmsZone;
        pc.eventFenceTop(c + n * zone.X - new FVector(0f, 0f, zone.Z), Mask4((-n).Rotation()));
        return true;
    }

    /// <summary>
    /// How far over the fence top there is room, or 0. OpenSCCT: Double Agent's fences are up to 10 deep and this
    /// game's box would come down on them, so a round climber may go up to <see cref="FenceDepth"/> further.
    /// </summary>
    private float FenceOver(Pawn p, FVector n)
    {
        FVector box = K.GE.FenceTopBox;
        FVector a = p.Location;
        FVector b = a + new FVector(0f, 0f, K.GE.FenceTopUp);
        if (!Clear(p, a, b, box)) return 0f;
        float most = K.GE.FenceTopOver + (GEs.RoundClimber ? FenceDepth : 0f);
        for (float over = K.GE.FenceTopOver; over <= most; over += FenceDepthStep)
        {
            FVector cc = b - n * over;
            if (!Clear(p, b, cc, box)) return 0f;
            if (Clear(p, cc, cc - new FVector(0f, 0f, K.GE.FenceTopDown), box)) return over;
        }

        return 0f;
    }

    /// <summary>How far the move over a fence top carries the pawn (see <see cref="FenceOver"/>).</summary>
    public float FenceCrossing(Pawn Pawn)
    {
        NotNull(Pawn);
        return GEs.RoundClimber && FenceOver(Pawn, -YawForward(Pawn.Rotation)) is > 0f and var over ? over : K.GE.FenceTopOver;
    }

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: the deepest fence of the converted Double Agent maps is 10 deep, and the far hold reaches 18 further than the original's")]
    private const float FenceDepth = 16f, FenceDepthStep = 4f;

    /// <summary>
    /// The ledge along the top of a climbed fence, for a round climber. OpenSCCT: most Double Agent fences have one and
    /// no FENCE edge. The pawn must be able to climb on from it. A FENCE edge nearby rules it out.
    /// </summary>
    private GERecord? LedgeOnFence(Pawn p, ISBasePawnPhysics sb)
    {
        FVector fwd = YawForward(p.Rotation);
        FVector zone = sb.m_LedgeGrabArmsZone;
        FVector hands = p.Location + fwd * zone.X + new FVector(0f, 0f, zone.Z);
        GERecord? ledge = null;
        float nearest = FenceLedgeReach;
        foreach (GEHit found in SearchGEs(p, hands, FenceLedgeReach))
        {
            if (found.GE.Kind == GEKind.FENCE) return null;
            if (found.GE.Kind != GEKind.LG || found.Distance >= nearest) continue;
            FVector c = GEClosestPoint(found.GE, hands, out FVector dir);
            FVector n = LedgeNormal(dir, fwd);
            if ((fwd | n) >= K.GE.GrabFacing ||
                !LedgeHangAllowed(p, sb, found.GE, c, n, K.GE.LedgeWindowLow, FenceLedgeAbove, out FVector from, out FVector hang) ||
                !Clear(p, from, hang, K.LedgeClearanceExtent) ||
                !CanExitLedge(Collision, p, hang, -n, found.GE, GEs, p.Level.GEActivationMask, _fenceHits, sb.m_LedgeGrabArmsRadius, K.Flags.Clearance)) continue;
            ledge = found.GE;
            nearest = found.Distance;
        }

        return ledge;
    }

    private readonly List<GEHit> _fenceHits = [];

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: the climb ends 73 under the top of the wire, which is 44 above the hang from a ledge there")]
    private const float FenceLedgeAbove = 48f, FenceLedgeReach = 52f;

    /// <summary>A rotator with every component masked to a multiple of 4.</summary>
    private static FRotator Mask4(FRotator r) => new(r.Pitch & ~3, r.Yaw & ~3, r.Roll & ~3);

    // ---- CheckFeetZone and CheckBackFeetZone --------------------------------------------------------------

    /// <summary>Sets ZipP1 and ZipP2 from the nearest GE in the feet zone and runs its feet test.</summary>
    [UcNative("ASPlayerController::execCheckFeetZone", Exe = 0x10aa7a80, Editor = 0x111f26c0)]
    [PortOf("nat:SBase.SPlayerController.CheckFeetZone", Spec = "spec/native/physics-ge-queries.md#6-checkfeetzone")]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rule 6")]
    public void CheckFeetZone(Pawn Pawn)
    {
        NotNull(Pawn);
        if (Pawn is not ISBasePawnPhysics sb || Pawn.Controller is not ISPlayerControllerPhysics pc || sb.m_CurrentFeetRadius == 0f)
        {
            return;
        }

        FVector z = FeetZonePoint(Pawn, sb.m_CurrentFeetZone);
        List<GEHit> hits = SearchGEs(Pawn, z, sb.m_CurrentFeetRadius);
        int best = Nearest(hits, 0);
        if (best < 0)
        {
            return;
        }

        GERecord ge = hits[best].GE;
        EPhysics previousPhysics = Pawn.Physics;
        sb.ZipP1 = ge.P0;
        sb.ZipP2 = ge.P1;
        switch (ge.Kind)
        {
            case GEKind.LG:
                CheckLedgeGrabFeet(Pawn, sb, pc, ge, z);
                break;
            case GEKind.LADDER:
                CheckLadderFeet(Pawn, sb, pc, ge, z);
                break;
            case GEKind.PIPE:
                CheckPipeFeet(Pawn, sb, pc, ge, z);
                break;
        }
        AttachMovingGE(Pawn, ge, previousPhysics);
    }

    /// <summary>The LG feet test: a low ledge ahead at the feet, not falling, with room up and over.</summary>
    [UcNative("ASPlayerController::CheckLedgeGrabFeet", Exe = 0x10aa8b00, Editor = 0x111ed2f0)]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rule 6 (CheckLedgeGrabFeet)")]
    private void CheckLedgeGrabFeet(Pawn p, ISBasePawnPhysics sb, ISPlayerControllerPhysics pc, GERecord ge, FVector z)
    {
        if (p.Velocity.Z < K.GE.FeetMinVelocityZ)
        {
            return;
        }

        FVector loc = p.Location;
        FVector fwd = p.Rotation.Vector();
        FVector c = GEClosestPoint(ge, z, out FVector dir);
        bool ahead = (fwd | (c - loc)) > 0f;
        var n = new FVector(dir.Y, -dir.X, 0f);
        if (ahead && (fwd | n) > 0f)
        {
            n = -n;
        }

        var l = new FVector(loc.X, loc.Y, StandingZ(p, sb));
        float top = c.Z + K.GE.FeetTop;
        float dx = c.X - l.X;
        float dy = c.Y - l.Y;
        if ((fwd | n) >= K.GE.GrabFacing || !ahead || l.Z < top || l.Z >= top + K.GE.FeetWindow ||
            LocalVelocity(p).X <= K.GE.MinForwardSpeed || dx * dx + dy * dy >= K.GE.FeetDistSq)
        {
            return;
        }

        FVector box = K.LedgeClearanceExtent;
        if (sb.SPawnType == PawnType.SPAWNDEFENSE &&
            !Collision.LineCheck(out _, p, l - new FVector(0f, 0f, K.GE.FeetMercFloorProbe), l, box, K.Flags.Clearance))
        {
            return;
        }

        var up = new FVector(l.X, l.Y, top + K.GE.FeetUp);
        if (Clear(p, l, up, box) && Clear(p, up, up - n * K.GE.FeetOver, box))
        {
            pc.eventFeetLedge();
        }
    }

    /// <summary>The ladder feet test: at the top, facing and pushing out over the climbing side.</summary>
    [UcNative("ASPlayerController::CheckLadderFeet", Exe = 0x10aa8640, Editor = 0x111ecf30)]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rule 6 (CheckLadderFeet)")]
    [Provenance(ProvenanceKind.Estimated, "The flags of the two (35, 35, 87.5) segments are not given; the clearance flags 0x2df are used")]
    private void CheckLadderFeet(Pawn p, ISBasePawnPhysics sb, ISPlayerControllerPhysics pc, GERecord ge, FVector z)
    {
        GEClosestPoint(ge, z, out FVector n);
        FVector fwd = p.Rotation.Vector();
        if ((n | fwd) <= K.GE.LadderTopFacing || (n | p.Acceleration.SafeNormal()) <= K.GE.LadderTopFacing ||
            ge.P0.Z >= z.Z + K.GE.LadderTopAbove || ge.P1.Z >= z.Z + K.GE.LadderTopAbove)
        {
            return;
        }

        FVector top = ge.P1.Z >= ge.P0.Z ? ge.P1 : ge.P0;
        float back = K.GE.LadderTopSpot - sb.m_NarrowLadderArmsZone.X;
        var spot = new FVector(top.X - back * n.X, top.Y - back * n.Y, p.Location.Z + PrePivotChange(p, sb).Z);
        FVector loc = p.Location;
        var narrow = new FVector(35f, 35f, K.GE.LadderTopBoxZ);
        var lift = new FVector(0f, 0f, K.GE.LadderTopLift);
        if (!Clear(p, new FVector(loc.X, loc.Y, spot.Z) + lift, spot + lift, narrow, K.Flags.PawnsAndMovers))
        {
            return;
        }

        FVector box = K.LedgeClearanceExtent;
        FVector outPoint = spot + n * K.GE.LadderTopSpot;
        if (!Clear(p, spot, outPoint, box) || !Clear(p, outPoint, outPoint - new FVector(0f, 0f, K.GE.LadderTopDown), box))
        {
            return;
        }

        sb.m_geoNormal = n;
        sb.vVandammePos = spot;
        pc.eventTopLadder();
    }

    /// <summary>The pipe feet test: at the top, facing and pushing out, with room down the pipe.</summary>
    [UcNative("ASPlayerController::CheckPipeFeet", Exe = 0x10aa8080, Editor = 0x111ec970)]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rule 6 (CheckPipeFeet)")]
    [Provenance(ProvenanceKind.Decoded, "game 0x10aa8080: raw controller stick limit; 0x10aa8264 chooses the side from (pawnXY - pipeXY) cross N, shifts the spot one radius sideways, then tests the raised approach before the descent")]
    private void CheckPipeFeet(Pawn p, ISBasePawnPhysics sb, ISPlayerControllerPhysics pc, GERecord ge, FVector z)
    {
        GEClosestPoint(ge, z, out FVector n);
        FVector fwd = p.Rotation.Vector();
        FVector acc = p.Acceleration;
        bool fastInput = p.Controller is PlayerController player &&
            player.aForward * player.aForward + player.aStrafe * player.aStrafe >= K.GE.PipeTopStickSq;
        if (fastInput || (n | fwd) <= K.GE.PipeTopFacing || (n | acc.SafeNormal()) <= K.GE.PipeTopFacing ||
            ge.P0.Z >= z.Z || ge.P1.Z >= z.Z)
        {
            return;
        }

        FVector top = ge.P1.Z >= ge.P0.Z ? ge.P1 : ge.P0;
        float back = p.CollisionRadius + K.GE.PipeTopGap;
        var spot = new FVector(top.X - back * n.X, top.Y - back * n.Y, p.Location.Z + K.GE.PipeTopLift);
        float h = p.CollisionHeight;
        FVector towardPawn = new FVector(p.Location.X - top.X, p.Location.Y - top.Y, 0f).SafeNormal();
        bool left = (towardPawn ^ n).Z <= 0f;
        var right = new FVector(-n.Y, n.X, 0f);
        spot += right * (left ? p.CollisionRadius : -p.CollisionRadius);

        // Start beside the pipe, so the descent clip's sideways travel ends on it without a snap of one radius.
        var lift = new FVector(0f, 0f, K.GE.PipeTopApproachLift);
        var approach = new FVector(p.Location.X, p.Location.Y, spot.Z) + lift;
        var approachBox = new FVector(35f, 35f, h - K.GE.PipeTopApproachShrink);
        if (!Clear(p, approach, spot + lift, approachBox))
        {
            return;
        }

        FVector offset = left ? K.GE.PipeTopLeftProbe : K.GE.PipeTopRightProbe;
        FVector a = spot + n * offset.X;
        FVector b = a - right * offset.Y;
        FVector c = b + new FVector(0f, 0f, offset.Z);
        // Trap: 0x10aa83ee and 0x10aa84ad read the controller, not its pawn. These two horizontal probes use its 22 uu
        // half-height. The downward probe uses the standing height.
        float probeHeight = p.Controller!.CollisionHeight;
        if (Clear(p, spot, a, new FVector(K.GE.PipeTopNarrowBox, K.GE.PipeTopNarrowBox, probeHeight)) && Clear(p, a, b, new FVector(35f, 35f, probeHeight)) &&
            Clear(p, b, c, K.LedgeClearanceExtent))
        {
            sb.m_geoNormal = n;
            sb.vVandammePos = spot;
            pc.eventTopPipe(left);
        }
    }

    /// <summary>
    /// True when the GE nearest to the feet zone mirrored behind the pawn, at standing height, is an LG. Writes ZipP1,
    /// ZipP2 and vBackFeetNormal.
    /// </summary>
    [UcNative("ASPlayerController::execCheckBackFeetZone", Exe = 0x10aa7e00, Editor = 0x111ec6d0)]
    [UcNative("ASPlayerController::CheckBackLedgeGrabFeet", Editor = 0x111e4ef0)]
    [PortOf("nat:SBase.SPlayerController.CheckBackFeetZone", Spec = "spec/native/physics-ge-queries.md#7-checkbackfeetzone---bool")]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rule 7; ANSWERS-physics 14")]
    public bool CheckBackFeetZone(Pawn Pawn)
    {
        NotNull(Pawn);
        if (Pawn is not ISBasePawnPhysics sb || sb.m_CurrentFeetRadius == 0f)
        {
            return false;
        }

        FVector o = sb.m_CurrentFeetZone;
        FVector point = FeetZonePoint(Pawn, new FVector(-o.X, o.Y, o.Z));
        if (sb.ZoneConfig != 0)
        {
            point.Z = point.Z - Pawn.Location.Z + StandingZ(Pawn, sb);
        }

        List<GEHit> hits = SearchGEs(Pawn, point, sb.m_CurrentFeetRadius);
        int best = Nearest(hits, 0);
        if (best < 0 || hits[best].GE.Kind != GEKind.LG)
        {
            return false;
        }

        GERecord ge = hits[best].GE;
        sb.ZipP1 = ge.P0;
        sb.ZipP2 = ge.P1;
        GEClosestPoint(ge, point, out FVector dir);
        var n = new FVector(dir.Y, -dir.X, 0f);
        sb.vBackFeetNormal = (Pawn.Rotation.Vector() | n) <= 0f ? n : -n;
        return true;
    }

    // ---- top-exit tests ------------------------------------------------------------------------------------

    /// <summary>
    /// What a hanging pawn can do on its ledge. 1: stand (up 210.8, forward 57.8). 2: crouch (up 206.1, forward 75.7).
    /// 3: also vault over. 4: climb a barrier above the ledge, crouched. 0: nothing. bCrouchOnly tests only the crouch.
    /// </summary>
    [UcNative("ASBasePawn::TestTopLedge", Exe = 0x10ae3270, Editor = 0x1120f610)]
    [PortOf("nat:SBase.SPlayerController.TestTopLedge", Spec = "spec/native/physics-ge-queries.md#8-testtopledgebcrouchonly---int")]
    [PortOf("nat:SBase.SPlayerController.TestTopLedge", Spec = "spec/native/natives2-traversal.md#9-testtopledge-result-4-completes-physics-ge-queriesmd-rule-8")]
    [Provenance(ProvenanceKind.Decoded, "physics-ge-queries.md rule 8, natives2-traversal.md rule 9, ANSWERS-moveset.md correction 1")]
    public int TestTopLedge(Pawn Pawn, bool bCrouchOnly)
    {
        NotNull(Pawn);
        Pawn p = Pawn;
        p.Rotation.GetAxes(out FVector fwd, out FVector right, out _);
        FVector loc = p.Location;
        ISBasePawnPhysics? sb = p as ISBasePawnPhysics;
        int result = TestTopLedge(p, sb, loc, fwd, right, bCrouchOnly, round: false);
        return result == 0 && GEs.RoundClimber ? TestTopLedge(p, sb, loc, fwd, right, bCrouchOnly, round: true) : result;
    }

    private int TestTopLedge(Pawn p, ISBasePawnPhysics? sb, FVector loc, FVector fwd, FVector right, bool crouchOnly, bool round)
    {
        int result = PullUpClearance(Collision, p, loc, fwd, crouchOnly, K.Flags.Clearance, round);
        if (crouchOnly) return result;

        if (result != 0)
        {
            return VaultClear(p, sb, loc, fwd, K.Flags.Clearance, dropAlongForward: false, round) ? 3 : result;
        }

        if (sb is null || !FindArmsGE(p, K.GE.TopBarrierZone, sb.m_CurrentArmsRadius, out GERecord? best, out GERecord? second))
        {
            return 0;
        }

        return BarrierAboveClear(Collision, p, loc, fwd, right, sb.ZipP1, sb.ZipP2, best, second, K.Flags.Clearance, round) ? 4 : 0;
    }

    private static int PullUpClearance(ICollisionWorld world, Pawn p, FVector hang, FVector forward, bool crouchOnly, ETraceFlags flags, bool round)
    {
        FVector box = K.LedgeClearanceExtent;
        if (!crouchOnly && !round)
        {
            FVector up = hang + new FVector(0f, 0f, K.GE.TopStandUp);
            if (HasRoom(world, p, hang, up, box, flags, round: false) &&
                HasRoom(world, p, up, up + forward * K.GE.TopStandForward, box, flags, round: false)) return 1;
        }

        if (round)
        {
            return RoundPullUp(world, p, hang, forward, flags, out _) ? 2 : 0;
        }

        var start = new FVector(hang.X, hang.Y, hang.Z - (p.CollisionHeight - p.CrouchHeight));
        FVector crouchUp = start + new FVector(0f, 0f, K.GE.TopCrouchUp);
        var crouchBox = new FVector(box.X, box.Y, p.CrouchHeight);
        return HasRoom(world, p, start, crouchUp, crouchBox, flags, round: false) &&
               HasRoom(world, p, crouchUp, crouchUp + forward * K.GE.TopCrouchForward, crouchBox, flags, round: false) ? 2 : 0;
    }

    /// <summary>
    /// The round body's crouched pull-up. Window frames stand over their ledges, so it may end higher.
    /// </summary>
    private static bool RoundPullUp(ICollisionWorld world, Pawn p, FVector hang, FVector forward, ETraceFlags flags, out float lift)
    {
        float radius = K.LedgeClearanceExtent.X;
        var start = new FVector(hang.X, hang.Y, hang.Z - (p.CollisionHeight - p.CrouchHeight));
        for (lift = 0f; lift <= K.GE.RoundLipMax; lift += K.GE.RoundLipStep)
        {
            FVector up = start + new FVector(0f, 0f, K.GE.TopCrouchUp + lift);
            if (!world.RoundClear(p, start, up, K.GE.RoundUpRadius, p.CrouchHeight, flags, out _))
            {
                break;
            }

            if (world.RoundClear(p, up, up + forward * K.GE.TopCrouchForward, radius, p.CrouchHeight, flags, out _))
            {
                return true;
            }
        }

        lift = 0f;
        return false;
    }

    /// <summary>Whether a crouched pull-up has room, and how much higher it ends. Client and server both ask.</summary>
    public bool CrouchPullUp(Pawn Pawn, out float Lift)
    {
        NotNull(Pawn);
        Lift = 0f;
        Pawn.Rotation.GetAxes(out FVector fwd, out _, out _);
        return PullUpClearance(Collision, Pawn, Pawn.Location, fwd, true, K.Flags.Clearance, round: false) != 0 ||
            GEs.RoundClimber && RoundPullUp(Collision, Pawn, Pawn.Location, fwd, K.Flags.Clearance, out Lift);
    }

    /// <summary>TestTopLedge for a hypothetical hang: whether it has any exit.</summary>
    public static bool CanExitLedge(ICollisionWorld world, Pawn probe, FVector hang, FVector forward, GERecord ledge,
        GEIndex ges, byte activationMask, List<GEHit> hits, float armsRadius, ETraceFlags flags)
    {
        if (PullUpClearance(world, probe, hang, forward, false, flags, round: false) != 0 ||
            ges.RoundClimber && PullUpClearance(world, probe, hang, forward, false, flags, round: true) != 0) return true;
        FVector zone = hang + forward * K.GE.TopBarrierZone.X + new FVector(0f, 0f, K.GE.TopBarrierZone.Z);
        SearchGEs(ges, zone, armsRadius, activationMask, hits);
        if (!SelectArmsGE(hits, 0, out GERecord? best, out GERecord? second)) return false;
        var right = new FVector(-forward.Y, forward.X, 0f);
        return BarrierAboveClear(world, probe, hang, forward, right, ledge.P0, ledge.P1, best, second, flags, ges.RoundClimber);
    }

    /// <summary>The vault test of TestTopLedge and CheckIfBarrier: 95 forward above the hands, then down.</summary>
    [Provenance(ProvenanceKind.Decoded, "natives2-traversal.md rule 9: the rise is m_LedgeGrabArmsZone.Z + 45 (117 + 45 by default)")]
    private bool VaultClear(Pawn p, ISBasePawnPhysics? sb, FVector loc, FVector fwd, ETraceFlags flags, bool dropAlongForward, bool round = false)
    {
        FVector box = K.LedgeClearanceExtent;
        var vaultBox = new FVector(box.X, box.Y, K.GE.TopVaultBoxZ);
        float rise = sb is null ? K.GE.TopVaultRise : sb.m_LedgeGrabArmsZone.Z + K.GE.TopVaultRiseAboveArms;
        var high = new FVector(loc.X, loc.Y, loc.Z + rise);
        FVector over = high + fwd * K.GE.TopVaultForward;
        // CheckIfBarrier measures the drop from the forward point (its Z moves with a pitched rotation).
        float dropBase = dropAlongForward ? loc.Z + fwd.Z * K.GE.TopVaultForward : loc.Z;
        var drop = new FVector(over.X, over.Y, dropBase + K.GE.TopVaultDrop);
        return Clear(p, high, over, vaultBox, flags, round) && Clear(p, over, drop, vaultBox, flags, round);
    }

    /// <summary>
    /// TestTopLedge result 4 (natives2-traversal.md rule 9 steps 2 to 7). The upper ledge is 90 to 102 from the current
    /// one. Four boxes must be clear: up, aside, forward from the top of the first, and up to Location.Z + 173.
    /// </summary>
    private bool BarrierAboveClear(Pawn p, FVector loc, FVector fwd, FVector right, FVector ledgeA, FVector ledgeB,
        GERecord? best, GERecord? second, ETraceFlags flags) =>
        BarrierAboveClear(Collision, p, loc, fwd, right, ledgeA, ledgeB, best, second, flags, round: false);

    private static bool BarrierAboveClear(ICollisionWorld world, Pawn p, FVector loc, FVector fwd, FVector right, FVector ledgeA, FVector ledgeB,
        GERecord? best, GERecord? second, ETraceFlags flags, bool round)
    {
        GERecord? upper = best is { Kind: GEKind.LG } ? best : second is { Kind: GEKind.LG } ? second : null;
        if (upper is null)
        {
            return false;
        }

        float dz = SvmMath.Abs(ledgeA.Z - upper.P0.Z);
        if (!(dz > K.GE.TopBarrierLow && dz < K.GE.TopBarrierHigh) ||
            !InsideSegment(loc - right * K.GE.TopBarrierLeft, upper.P0, upper.P1) ||
            !InsideSegment(loc + right * K.GE.TopBarrierRight, ledgeA, ledgeB))
        {
            return false;
        }

        float h = p.CollisionHeight;
        FVector box = K.LedgeClearanceExtent;
        var standBox = new FVector(box.X, box.Y, h);
        var crouchBox = new FVector(box.X, box.Y, p.CrouchHeight);
        var a = new FVector(loc.X, loc.Y, upper.P0.Z + 2f * (p.CrouchHeight + 1f) - h);
        FVector b = a + right * (K.GE.TopBarrierRight - p.CollisionRadius);
        var aTop = new FVector(a.X, a.Y, a.Z + (h - p.CrouchHeight));
        FVector c = aTop + fwd * K.GE.TopBarrierForward;
        var d = new FVector(c.X, c.Y, loc.Z + K.GE.TopBarrierTop);
        return HasRoom(world, p, loc, a, standBox, flags, round) && HasRoom(world, p, a, b, standBox, flags, round) &&
               HasRoom(world, p, aTop, c, crouchBox, flags, round) && HasRoom(world, p, c, d, crouchBox, flags, round);
    }

    /// <summary>True when <paramref name="p"/> projects strictly inside the segment a-b.</summary>
    private static bool InsideSegment(FVector p, FVector a, FVector b)
    {
        FVector ab = b - a;
        float t = (p - a) | ab;
        return t > 0f && t < ab.SizeSquared();
    }

    /// <summary>
    /// Room to climb off the ladder top. <paramref name="iCanUncrouch"/> is 1 when there is also room to stand there (a
    /// thin box from 20 below to 79.5 above the exit).
    /// </summary>
    [UcNative("ASPlayerController::bTestTopLadder", Exe = 0x10ab0f10, Editor = 0x111e7c60)]
    [PortOf("nat:SBase.SPlayerController.bTestTopLadder", Spec = "spec/native/physics-ge-queries.md#9-btesttopladderout-icanuncrouch---bool")]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rule 9; ANSWERS-physics 20")]
    public bool bTestTopLadder(Pawn Pawn, out int iCanUncrouch)
    {
        NotNull(Pawn);
        iCanUncrouch = 0;
        bool merc = Pawn is ISBasePawnPhysics { SPawnType: PawnType.SPAWNDEFENSE };
        float up = merc ? K.GE.LadderExitUpMerc : K.GE.LadderExitUpSpy;
        float forward = merc ? K.GE.LadderExitForwardMerc : K.GE.LadderExitForwardSpy;
        FVector loc = Pawn.Location;
        FVector top = loc + new FVector(0f, 0f, up);
        FVector exit = top + YawForward(Pawn.Rotation) * forward;
        FVector box = K.LedgeClearanceExtent;
        if (!Clear(Pawn, loc, top, box) || !Clear(Pawn, top, exit, box, K.Flags.PawnsAndMovers))
        {
            return false;
        }

        var thin = new FVector(box.X, box.Y, K.GE.LadderUncrouchBoxZ);
        iCanUncrouch = Clear(Pawn, exit - new FVector(0f, 0f, K.GE.LadderUncrouchBelow), exit + new FVector(0f, 0f, K.GE.LadderUncrouchAbove), thin)
            ? 1
            : 0;
        return true;
    }

    // ---- CheckFence, CheckBarrier, wall jumps ---------------------------------------------------------------

    /// <summary>
    /// 1 for a climbable flat face in front of <paramref name="Pos"/> (centre and four corner probes on one plane), 2
    /// for a flat face that is not climbable, 0 for none. The normal points toward the pawn. No GE is involved.
    /// </summary>
    [UcNative("ASBasePawn::CheckFence", Exe = 0x10aceb90, Editor = 0x11207de0)]
    [PortOf("nat:SBase.SBasePawn.CheckFence", Spec = "spec/native/physics-ge-queries.md#10-checkfenceout-normal-out-wall-pos---int")]
    [Provenance(ProvenanceKind.Decoded, "spec/native/physics-ge-queries.md rule 10; ANSWERS-physics 21")]
    public int CheckFence(Pawn Pawn, out FVector Normal, out Actor? Wall, FVector Pos) =>
        CheckFence(Pawn, out Normal, out Wall, Pos, out _);

    private int CheckFence(Pawn p, out FVector normal, out Actor? wall, FVector pos, out FVector faceHit)
    {
        NotNull(p);
        normal = default;
        wall = null;
        faceHit = default;
        float r = p.CollisionRadius;
        float h = p.CollisionHeight;
        float reach = r + K.GE.FenceReach;
        FVector fwd = YawForward(p.Rotation);
        FVector P = pos;
        if (p is ISBasePawnPhysics sb)
        {
            P.Z = pos.Z - p.Location.Z + StandingZ(p, sb);
        }

        if (!Collision.LineCheck(out FCheckResult first, p, P + fwd * reach, P, default, K.Flags.Fence) || first.Material < 0)
        {
            return 0;
        }

        FVector n = (first.Normal | fwd) > 0f ? -first.Normal : first.Normal;
        int result = (first.MaterialFlags & OpenScct.Content.Collision.CollisionMaterialFlags.Climbable) != 0 ? 1 : 2;
        if (!FenceProbe(p, P, -n, reach, n, ref result))
        {
            return 0;
        }

        var side = new FVector(-n.Y, n.X, 0f);
        side = side.SafeNormal();
        float s = r + K.GE.FenceCornerSide;
        float u = h - K.GE.FenceCornerHeight;
        for (int i = 0; i < 4; i++)
        {
            FVector corner = P + side * ((i & 1) == 0 ? s : -s) + new FVector(0f, 0f, (i & 2) == 0 ? u : -u);
            if (!FenceProbe(p, corner, -n, reach, n, ref result))
            {
                return 0;
            }
        }

        normal = n;
        wall = first.Actor;
        faceHit = first.Location;
        return result;
    }

    private bool FenceProbe(Pawn p, FVector from, FVector dir, float reach, FVector n, ref int result)
    {
        if (!Collision.LineCheck(out FCheckResult h, p, from + dir * reach, from, default, K.Flags.Fence) || h.Material < 0)
        {
            return false;
        }

        FVector hn = (h.Normal | n) < 0f ? -h.Normal : h.Normal;
        if (SvmMath.Abs(hn.X - n.X) > K.GE.FenceNormalTolerance || SvmMath.Abs(hn.Y - n.Y) > K.GE.FenceNormalTolerance ||
            SvmMath.Abs(hn.Z - n.Z) > K.GE.FenceNormalTolerance)
        {
            return false;
        }

        if ((h.MaterialFlags & OpenScct.Content.Collision.CollisionMaterialFlags.Climbable) == 0)
        {
            result = 2;
        }

        return true;
    }
}
