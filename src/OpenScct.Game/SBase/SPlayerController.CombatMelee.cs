using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Combat;
using OpenScct.Game.Equipment;
using OpenScct.Physics.Collision;
using OpenScct.Provenance;
using K = OpenScct.Game.Combat.K;

namespace OpenScct.Game.SBase;

// Melee (spec/combat/melee-elbow-charge-berserk.md). The states are in SPlayerController.CombatMeleeStates.cs, the
// victims' reactions in SPlayerController.Combat.cs, and the merc's choice between charge, berserk and elbow is
// UseEdgeWeapon in SPlayerController.s_PlayerWalkingWeapon.cs.
public partial class SPlayerController
{
    private static readonly Name MNAME_AskServerToElbowAttack = new("AskServerToElbowAttack");
    private static readonly Name MNAME_ForceRotateTo = new("ForceRotateTo");
    private static readonly Name MNAME_ElbowRefused = new("ElbowRefused");
    private static readonly Name MNAME_Client_Vibration_Charge_Obstacle = new("Client_Vibration_Charge_Obstacle");
    private static readonly Name MNAME_s_ElbowShooting = new("s_ElbowShooting");
    private static readonly Name MNAME_EnemyIsStanding = new("EnemyIsStanding");
    private static readonly Name MNAME_EnemyIsCrouched = new("EnemyIsCrouched");
    private static readonly Name MNAME_s_Firing = new("s_Firing");
    private static readonly Name MNAME_AtakStAlFd2 = new("AtakStAlFd2");
    private static readonly Name MNAME_AtakStAlFd0 = new("AtakStAlFd0");
    private static readonly Name MNAME_AtakStAlDn0 = new("AtakStAlDn0");
    private static readonly AssetRef MSND_RifleButt = new("Sound_Persos.divers.Coup_crosse1");
    private static readonly AssetRef MSND_Elbow = new("Sound_Persos.divers.Coup_coude1");

    private float _lastBerserkEndTime = float.NegativeInfinity;

    /// <summary>Charging requires a full recovery interval after the spin finishes or is interrupted.</summary>
    public bool CanChargeAfterBerserk => !IsInState(WNAME_s_Berserk360) &&
        Level.TimeSeconds - fLastBerserkTime > fSecondBetweenChargeAndBerserk &&
        Level.TimeSeconds - _lastBerserkEndTime > fSecondBetweenChargeAndBerserk;

    private AssetRef MeleeSound => SBPawn is { WeaponLoaded: not 0 } ? MSND_RifleButt : MSND_Elbow;

    /// <summary>The merc's input scale after a charge (rule 3): half for 2 s, then back to full over 0.5 s.</summary>
    [PortOf("uc:SBase.SPlayerController:s_PlayerWalkingWeapon.PlayerMove", Spec = "spec/combat/melee-elbow-charge-berserk.md#who-presses-use-and-what-happens")]
    public float PostChargeSpeedFactor()
    {
        float t = Level.TimeSeconds - fLastChargingTime;
        return t < K.PostChargeSlowTime ? K.PostChargeSlowFactor : SvmMath.Min(K.PostChargeSlowFactor + (t - K.PostChargeSlowTime), 1f);
    }

    // ---- elbow ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The owner's elbow (rules 4 to 6): asks the server to strike the first pawn in front with a clear path. Without
    /// one, a blocked roll plays the whiff.
    /// </summary>
    [Uc("SBase.SPlayerController.FindPawnToElbowShotAndGoForIt", Sha1 = "a0435b8fb77601f40dab3633f739226568518f3c")]
    [PortOf("uc:SBase.SPlayerController:FindPawnToElbowShotAndGoForIt", Spec = "spec/combat/melee-elbow-charge-berserk.md#elbow-strike")]
    public bool FindPawnToElbowShotAndGoForIt(bool bCantRollCuzColl)
    {
        if (SBPawn is not { } me)
        {
            return false;
        }

        bool spy = me is SPawnAttaque;
        GameReplicationInfo? gri = GameReplicationInfo;
        if (gri is not null && !(spy ? gri.bAvlb_SPY_Elbow : gri.bAvlb_MERC_Elbow))
        {
            return false;
        }

        float now = Level.TimeSeconds;
        if (!eventCanElbowShock() || me.MyWeapon is { } w && (w.IsInState(CNAME_s_Reloading) || w.IsInState(MNAME_s_Firing)) ||
            (me.bIsCrouched && !me.CanUnCrouch()) || me.bStickyShocking ||
            (spy && now - fLastElbowAttackTime < fTimeBetweenElbowAttack) || (IManager?.HasUsableInteractions() ?? false))
        {
            return false;
        }

        if (CombatPorts.IsAnimating(me, K.AttackChannel))
        {
            Name clip = CombatPorts.AnimSequence(me, K.AttackChannel);
            if (clip == MNAME_AtakStAlFd2 || clip == MNAME_AtakStAlFd0 || clip == MNAME_AtakStAlDn0)
            {
                if (spy && me.WeaponLoaded == 0)
                {
                    bFireMode = 0;
                }

                return false;
            }
        }

        bool found = false;
        FVector facing = me.Rotation.Vector().SafeNormal();
        float cone = spy ? K.ElbowSpyCone : K.ElbowMercCone;
        ICollisionWorld? world = TraceHitZones.CollisionOf(this);
        foreach (Pawn p in XLevel.DynamicActors<Pawn>())
        {
            if (p is not SBasePawn m || ReferenceEquals(m, me) || (spy && m is not SPAWNDEFENSE))
            {
                continue;
            }

            if (!(FVector.Dist(m.Location, me.Location) < K.ElbowReach) || m.bStickyShocking ||
                !(now - m.iLastWakeTime > K.ElbowWakeProtection) || !(((m.Location - me.Location).SafeNormal() | facing) > cone))
            {
                continue;
            }

            found = true;
            var extent = new FVector(K.ElbowBox.X, K.ElbowBox.Y, me.bIsCrouched ? me.CrouchHeight : K.ElbowBox.Z);
            if (world is not null && world.LineCheck(out FCheckResult hit, me, m.Location, me.Location, extent, ETraceFlags.TRACE_AllColliding) &&
                !ReferenceEquals(hit.Actor, m))
            {
                continue;
            }

            AskServerToElbowAttack(m, 0, me, FVector.Zero, m.Location - me.Location, SDamageType.SDamage_ElbowShock);
            fLastElbowAttackTime = now;
            return true;
        }

        if ((found || !spy) && bCantRollCuzColl)
        {
            CombatPorts.ChangeEnumAction(me, SBasePawn.SA_ELBOW_ATTACK_MISSED, true);
            if (!spy)
            {
                me.MyWeapon?.GotoState(CNAME_s_ElbowShocking);
            }

            return true;
        }

        return false;
    }

    /// <summary>The server's elbow (rule 7), within 350 uu. The hit deals no damage.</summary>
    [Uc("SBase.SPlayerController.AskServerToElbowAttack", Sha1 = "41c2ea31b2c723e0fe50feed8dab2838bd6fb120")]
    [PortOf("uc:SBase.SPlayerController:AskServerToElbowAttack", Spec = "spec/combat/melee-elbow-charge-berserk.md#elbow-strike")]
    [PortOf("rep:SBase.SPlayerController.AskServerToElbowAttack", Spec = "spec/combat/melee-elbow-charge-berserk.md#network")]
    public void AskServerToElbowAttack(SBasePawn Target, int Damage, Pawn? instigatedBy, FVector HitLocation, FVector Momentum,
        SDamageType DamageType)
    {
        if (Role < ENetRole.ROLE_Authority)
        {
            CombatNet.ServerCall(this, new CombatCall(MNAME_AskServerToElbowAttack)
            {
                Actor1 = Target,
                Int1 = Damage,
                Actor2 = instigatedBy,
                Vector1 = HitLocation,
                Vector2 = Momentum,
                DamageType = DamageType,
            });
            PredictElbow(Target);
            return;
        }

        if (SBPawn is not { Health: > 0 } me || Target.Controller is not SPlayerController victim ||
            !CombatStateEvents.CanBeElbowShocked(victim) || !(FVector.Dist(Target.Location, me.Location) < K.ElbowServerReach))
        {
            AnswerElbowRefused();
            return;
        }

        if (IsRemotePlayer)
        {
            // The owner only names the target and never sends their own numbers.
            Damage = 0;
            instigatedBy = me;
            HitLocation = FVector.Zero;
            Momentum = Target.Location - me.Location;
            DamageType = SDamageType.SDamage_ElbowShock;
        }

        Target.m_AttackedBy = me;
        if (me is SPawnAttaque && Target is SPAWNDEFENSE && victim.IsInState(GadgetStates.s_UseObject_CamNetwork))
        {
            // OpenSCCT: a merc who looks through the camera network does not see it coming. It knocks him out like a drop on his head,
            // for less damage. No pill is named, so the damage is taken as it is, without the head's factor.
            victim.PawnTakeDamage(K.CamNetworkElbowDamage, me, Target.Location + new FVector(0f, 0f, Target.CollisionHeight),
                new FVector(0f, 0f, 1f), SDamageType.SDamage_DropAttacked);
            if (Target.Health > 0) DropMessage(Target);
        }
        else
        {
            victim.PawnTakeDamage(Damage, instigatedBy, HitLocation, Momentum, DamageType, 0, K.MeleeRefillable);
        }

        (Level.Game as SGameInfo)?.AddPoint(0, this, K.AP_D_KnockOut);
        TurnToward(me, Target);
        eventMirrorState(MNAME_s_ElbowShooting, ElbowLabel(me, Target));
    }

    private static Name ElbowLabel(SBasePawn me, SBasePawn target) =>
        me is SPawnAttaque && target.bIsCrouched ? MNAME_EnemyIsCrouched : MNAME_EnemyIsStanding;

    private float _elbowPredictedUntil;

    private bool IsElbowPredicted => Level.TimeSeconds < _elbowPredictedUntil;

    /// <summary>A client strikes at once. The server decides about the hit.</summary>
    private void PredictElbow(SBasePawn target)
    {
        if (SBPawn is { } me)
        {
            _elbowPredictedUntil = Level.TimeSeconds + K.ElbowPredictionTimeout;
            TurnToward(me, target);
            GotoState(MNAME_s_ElbowShooting, ElbowLabel(me, target));
        }
    }

    /// <summary>
    /// True when a state order from the server confirms the strike this client already shows. Any other order ends the
    /// prediction, and a strike ordered after it is followed like every state.
    /// </summary>
    private bool TakeElbowConfirmation(Name state)
    {
        bool confirmed = IsElbowPredicted && state == MNAME_s_ElbowShooting;
        _elbowPredictedUntil = 0f;
        if (confirmed && StateNode is not s_ElbowShooting)
        {
            // The clip was over first, and the server refused that change of state for its old acknowledgement.
            AskServerToFollow(StateNode.Name, default, true);
        }

        return confirmed;
    }

    /// <summary>The server tells a remote attacker that his strike hit nobody.</summary>
    private void AnswerElbowRefused()
    {
        if (IsRemotePlayer)
        {
            CombatNet.ClientCall(this, new CombatCall(MNAME_ElbowRefused));
        }
    }

    /// <summary>The strike becomes a miss: the clip is the same one, the player walks on and owes no wait for the next.</summary>
    private void ElbowRefused()
    {
        if (!IsElbowPredicted)
        {
            return;
        }

        fLastElbowAttackTime = 0f;
        EndPredictedElbow();
    }

    /// <summary>The strike state must not outlive the wait for the server's answer.</summary>
    private void CheckElbowTimeout()
    {
        if (_elbowPredictedUntil != 0f && !IsElbowPredicted)
        {
            EndPredictedElbow();
        }
    }

    private void EndPredictedElbow()
    {
        _elbowPredictedUntil = 0f;
        if (StateNode is s_ElbowShooting)
        {
            GotoWaitingStateCombat();
        }
    }

    /// <summary>The owner turns toward a target. The native rotation code takes the step.</summary>
    [Uc("SBase.SPlayerController.ForceRotateTo", Sha1 = "6071631e61fc98d60c7721a6389d1a4fc02a1a83")]
    [PortOf("uc:SBase.SPlayerController:ForceRotateTo", Spec = "spec/combat/melee-elbow-charge-berserk.md#network")]
    public void ForceRotateTo(FRotator Target, int Side, int Step)
    {
        if (IsRemotePlayer)
        {
            CombatNet.ClientCall(this, new CombatCall(MNAME_ForceRotateTo) { Rotation = Target, Int1 = Side, Int2 = Step });
            return;
        }

        FRTarget = Target;
        FRSide = Side;
        FRStep = Step;
        FRStepTime = Level.TimeSeconds;
    }

    // ---- charge ----------------------------------------------------------------------------------------------

    private bool _receivedOwnerChargeHit;

    /// <summary>Accepts one owner-reported charge contact without granting access to another player's actors.</summary>
    private void ReceiveOwnerChargeHit(in CombatCall call)
    {
        // A merc reports a bumped team mate after changing to s_PlayerCharging_HitFriend (rule 19). A spy's hit is
        // reported while still charging.
        bool charging = IsInState(WNAME_s_PlayerCharging) ||
            (IsInState(MNAME_s_PlayerCharging_HitFriend) && call.Target is SPAWNDEFENSE);
        if (_receivedOwnerChargeHit || ChargeShockFrozen || !charging ||
            SBPawn is not SPAWNDEFENSE { Health: > 0, bDeleteMe: false } attacker ||
            !ReferenceEquals(call.Actor1, attacker) || call.Target is not SBasePawn { Health: > 0, bDeleteMe: false } victim ||
            !ReferenceEquals(victim.XLevel, XLevel) || victim.Controller is not SPlayerController ||
            call.DamageType != SDamageType.SDamage_Charged || call.Int1 != (int)iChargeDamage ||
            call.Int2 != 0 || call.Int3 != K.MeleeRefillable || GameReplicationInfo is { bAvlb_MERC_Charge: false } ||
            !OwnerCallGuard.Met(attacker, victim, K.ElbowServerReach, -K.ElbowServerReach, K.ElbowServerReach) ||
            !HasSeen(attacker, victim))
        {
            return;
        }

        _receivedOwnerChargeHit = true;
        // Resolve damage and momentum from the server's pawns, through the ordinary immunity/team/damage rules.
        DamagePawn_C2S(victim, (int)iChargeDamage, attacker, victim.Location, victim.Location - attacker.Location,
            SDamageType.SDamage_Charged, 0, K.MeleeRefillable);
    }

    /// <summary>The charge target (rule 15): the current one, else the nearest visible enemy near the aim.</summary>
    [Uc("SBase.SPlayerController.FindTargetToCharge", Sha1 = "2f00e3c5388b2bc61fde7b88bc117c557b8d2e2c")]
    [PortOf("uc:SBase.SPlayerController:FindTargetToCharge", Spec = "spec/combat/melee-elbow-charge-berserk.md#merc-charge")]
    public bool FindTargetToCharge()
    {
        if (TargetPawn is not null)
        {
            return true;
        }

        if (SBPawn is not { } me)
        {
            return false;
        }

        ICollisionWorld? world = TraceHitZones.CollisionOf(this);
        FVector aim = MyDesiredRotation.Vector();
        SBasePawn? best = null;
        float bestDist = float.MaxValue;
        foreach (Pawn p in XLevel.DynamicActors<Pawn>())
        {
            if (p is not SBasePawn t || ReferenceEquals(t, me) || t.SPawnType == me.SPawnType || t.Health <= 0)
            {
                continue;
            }

            FVector d = t.Location - new FVector(0f, 0f, K.ChargeTargetDrop) - me.Location;
            float dist = d.Size();
            if (!((aim | d.SafeNormal()) > K.ChargeTargetCone) || !(dist < K.ChargeTargetRange) || !(dist < bestDist))
            {
                continue;
            }

            if (world is not null && !world.FastTrace(t.Location, me.Location + CombatPorts.EyePosition(me)))
            {
                continue;
            }

            best = t;
            bestDist = dist;
        }

        TargetPawn = best;
        return best is not null;
    }

    /// <summary>The charge ending (rule 18): first the 0.4 s run-out, then armed walking.</summary>
    [Uc("SBase.SPlayerController.s_PlayerCharging.FinDeCharge", Sha1 = "2366a6c31ee6a8d1152f164440939e26f62b1cb3")]
    [PortOf("uc:SBase.SPlayerController:s_PlayerCharging.FinDeCharge", Spec = "spec/combat/melee-elbow-charge-berserk.md#merc-charge")]
    public void FinDeCharge()
    {
        if (!bFinDeChargeEnCours)
        {
            bFinDeChargeEnCours = true;
            SetTimer(K.ChargeSecondPhase, false);
            SBPawn?.MyWeapon?.GotoState(MNAME_s_Charging_End);
            if (SBPawn is { } pawn)
            {
                CombatPorts.ChangeEnumAction(pawn, SBasePawn.SA_RUN_ST_2H, false);
            }

            return;
        }

        eventChangeState(CNAME_s_PlayerWalkingSt2H);
    }

    private static readonly Name MNAME_s_Charging_End = new("s_Charging_End");

    /// <summary>The obstacle rumble of a berserk hit (reliable server to owner).</summary>
    [Uc("SBase.SPlayerController.Client_Vibration_Charge_Obstacle", Sha1 = "5bce48fd0f37127e8f92f5e0be9188aa947a0989")]
    [PortOf("uc:SBase.SPlayerController:Client_Vibration_Charge_Obstacle", Spec = "spec/combat/melee-elbow-charge-berserk.md#network")]
    public void Client_Vibration_Charge_Obstacle()
    {
        if (IsRemotePlayer)
        {
            CombatNet.ClientCall(this, new CombatCall(MNAME_Client_Vibration_Charge_Obstacle));
            return;
        }

        CombatFx.Notify(this, CombatFx.Vibration_Charge_Obstacle);
    }

    /// <summary>The 35 hp charge hit (sent by the charging owner, rule 19).</summary>
    private void ChargeDamage(SBasePawn Victim, SBasePawn From, SDamageType Type) =>
        DamagePawn_C2S(Victim, (int)iChargeDamage, From, Victim.Location, Victim.Location - From.Location, Type, 0, K.MeleeRefillable);

    /// <summary>Turns the charger toward the pawn they hit (rule 19, as rule 7).</summary>
    private void TurnToward(SBasePawn me, Actor other)
    {
        FVector dir = (other.Location - me.Location).SafeNormal();
        me.Rotation.GetAxes(out FVector x, out _, out _);
        ForceRotateTo(dir.Rotation(), (dir ^ x).Z < 0f ? 1 : -1, K.ForceRotateStep);
    }
}
