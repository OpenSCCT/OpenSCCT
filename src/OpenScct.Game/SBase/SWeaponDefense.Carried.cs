using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.Equipment;
using K = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.SBase;

public partial class SWeaponDefense
{
    private float _nextCarriedShot;
    private float _carriedReloadUntil;
    private float _nextCarriedReload;
    private bool _ownReloadRuns;
    private int _seenAmmoRevision;
    private bool _hasClientShotClock;
    private float _clientShotOrigin, _serverShotOrigin, _lastClientShotTime, _nextClientShotTime;
    // How far the client's shot clock may run ahead of the server's: one second of delayed shots in a reliable batch.
    private const float MaximumShotClockLead = 1f;
    private CallAllowance _shots;
    private float _burst, _burstAt = float.MinValue;

    /// <summary>
    /// The laser bit for clients up to 0.8.172, which use the laser only when the gun says it carries one. The server
    /// always sets it and nothing here reads it.
    /// </summary>
    public const int BuiltInLaserMask = 1;
    public int AttachmentMask;
    public int CarriedClip;
    public int CarriedAmmo;
    public int CarriedShot;
    public int CarriedAmmoRevision;

    public void PublishCarriedAmmo()
    {
        if (Role != ENetRole.ROLE_Authority) return;
        CarriedClip = ClipAmmo; CarriedAmmo = Ammo; CarriedShot = ShotCounter; CarriedAmmoRevision++;
    }

    public void TickCarriedAmmo()
    {
        if (Instigator is not SBasePawn pawn) return;
        if (Role == ENetRole.ROLE_Authority)
        {
            if (_carriedReloadUntil > 0 && !CanUseOwnedWeapon(pawn))
            {
                CancelCarriedReload();
                // The owner may believe that it went through.
                PublishCarriedAmmo();
            }
            if (_carriedReloadUntil > 0 && OwnerCallGuard.Now(this) >= _carriedReloadUntil)
            {
                FinishCarriedReload();
            }
            if (CarriedAmmoRevision == 0 || CarriedClip != ClipAmmo || CarriedAmmo != Ammo || CarriedShot != ShotCounter)
                PublishCarriedAmmo();
        }
        else if (CarriedAmmoRevision > 0 && CarriedAmmoRevision != _seenAmmoRevision)
        {
            _seenAmmoRevision = CarriedAmmoRevision;
            int pending = Modes.PracticeRules.ResourcesInfinite(this) ? 0 : System.Math.Max(0, ShotCounter - CarriedShot);
            ClipAmmo = System.Math.Max(0, CarriedClip - pending);
            Ammo = System.Math.Max(0, CarriedAmmo - pending);
        }
    }

    public void CancelCarriedReload() => _carriedReloadUntil = 0;

    private bool CanUseOwnedWeapon(SBasePawn pawn) => pawn.Health > 0 && !pawn.bDeleteMe &&
        !pawn.bSleeping && !pawn.bLyingOnGround && !pawn.bStickyShocking && pawn.m_AttackedBy is null &&
        ReferenceEquals(pawn.MyWeapon, this);

    /// <summary>How long the server lets a reload take.</summary>
    protected virtual float AuthoritativeReloadSeconds() => ViewModelClips.DataOf(AFirstReloSt).Seconds(1f);

    /// <summary>
    /// A remote owner's reload with their shot count. Shots can get lost (a movement reset drops the calls behind it).
    /// An old count would take them off the new magazine.
    /// </summary>
    public void ReceiveOwnerReload(int shots, bool cutOff)
    {
        CatchUpShots(shots);
        if (cutOff)
        {
            CancelCarriedReload();
            return;
        }

        RequestCarriedReload();
    }

    /// <summary>
    /// The owner's reload state ended before its clip: he used something, took out a mine or put the gun away. The
    /// server's reload ends too and loads nothing. Otherwise it would refuse his shots until its end.
    /// </summary>
    private void CutOffCarriedReload()
    {
        if (!_ownReloadRuns) return;
        _ownReloadRuns = false;
        if (Role == ENetRole.ROLE_Authority) CancelCarriedReload();
        else SendOwnerReload(cutOff: true);
    }

    private void SendOwnerReload(bool cutOff)
    {
        if (OwnerPC is not { } pc) return;
        CombatServices.Net(this).ServerCall(pc, new CombatCall(new Name("ReloadCarriedPrimary"))
            { Target = this, Int1 = ShotCounter, Bool1 = cutOff });
    }

    public void RequestCarriedReload()
    {
        if (Instigator is not SBasePawn pawn) return;
        if (Role < ENetRole.ROLE_Authority && OwnerPC is not null)
            SendOwnerReload(cutOff: false);
        else if (CanUseOwnedWeapon(pawn) && _carriedReloadUntil <= 0 && ClipAmmo < ClipMaxAmmo && Ammo > ClipAmmo)
        {
            // A clock that keeps real time: the owner goes on reloading while a stalled server drops ticks.
            _carriedReloadUntil = System.Math.Max(OwnerCallGuard.Now(this), _nextCarriedReload) + AuthoritativeReloadSeconds();
        }
    }

    private void FinishCarriedReload()
    {
        // A reload that a shot ended early still takes its full time, or every reload could be shorter.
        _nextCarriedReload = _carriedReloadUntil;
        _carriedReloadUntil = 0;
        ClipAmmo = System.Math.Min(ClipMaxAmmo, Ammo);
        PublishCarriedAmmo();
    }

    /// <summary>
    /// The owner's reload can end a few ticks before the server's: commands run before the world step, and jitter moves
    /// them. Their first shot then finishes the server's reload.
    /// </summary>
    private bool ReloadAllowsShot()
    {
        if (_carriedReloadUntil <= 0) return true;
        if (_carriedReloadUntil - OwnerCallGuard.Now(this) > K.OwnerReloadLead) return OwnerCallGuard.Refuse(this, OwnerCheck.ShotReload);
        FinishCarriedReload();
        return true;
    }

    private bool AcceptCarriedShot()
    {
        if (Instigator is not SBasePawn pawn) return false;
        bool accept = CanUseOwnedWeapon(pawn) && ReloadAllowsShot() && ClipAmmo > 0 && Ammo > 0 && AcceptShotClock();
        if (accept)
        {
            if (OwnerPC is { IsRemotePlayer: true } && !Modes.PracticeRules.ResourcesInfinite(this)) { ClipAmmo--; Ammo--; }
        }
        if (OwnerPC is { IsRemotePlayer: true } pc)
        {
            PublishCarriedAmmo();
            CombatServices.Net(this).ClientCall(pc, new CombatCall(new Name("WeaponAmmoState"))
                { Target = this, Int1 = ClipAmmo, Int2 = Ammo, Int3 = ShotCounter });
        }
        return accept;
    }

    private bool AcceptShotClock()
    {
        float now = OwnerCallGuard.Now(this);
        float rate = System.Math.Max(Sim.DeltaTime, RateOfFire);
        float tolerance = Sim.DeltaTime * 2;
        if (ActiveClientShotTime is not { } stamp)
        {
            if (now + tolerance < _nextCarriedShot) return false;
            _nextCarriedShot = System.Math.Max(now, _nextCarriedShot) + rate;
            return true;
        }
        if (!float.IsFinite(stamp) || stamp < 0) return false;
        if (_hasClientShotClock)
        {
            if (stamp <= _lastClientShotTime || stamp + tolerance < _nextClientShotTime ||
                stamp - (double)_clientShotOrigin > now - (double)_serverShotOrigin + MaximumShotClockLead)
                return OwnerCallGuard.Refuse(this, OwnerCheck.ShotRate);
        }

        // The owner's clock may fall behind, which would let them save up an idle spell and spend it in one tick. The
        // server's clock allows about a second of saved shots. The refill is a little faster than the gun, so steady
        // fire recovers.
        if (!OwnerCallGuard.Take(ref _shots, this, rate * K.OwnerShotRefill,
                System.Math.Max(K.OwnerShotBurst, rate + K.OwnerRefireSlack), OwnerCheck.ShotRate)) return false;
        if (!_hasClientShotClock)
        {
            _hasClientShotClock = true;
            _clientShotOrigin = stamp;
            _serverShotOrigin = now;
        }
        _lastClientShotTime = stamp;
        _nextClientShotTime = System.Math.Max(stamp, _nextClientShotTime) + rate;
        return true;
    }

    /// <summary>
    /// How far into a burst a remote owner's shot is, counted like NativeTickSWeaponDefense at its fastest decay. A
    /// higher claim stands, because it only spreads the owner's own shots.
    /// </summary>
    private int CountedBurst(int claimed)
    {
        if (OwnerPC is not { IsRemotePlayer: true }) return claimed;
        float at = ActiveClientShotTime ?? XLevel.WorldTimeSeconds;
        float idle = _burstAt == float.MinValue ? 0f : SvmMath.Max(0f, at - _burstAt - RateOfFire - Sim.DeltaTime);
        _burst = SvmMath.Max(0f, _burst - idle / K.BulletInARowDecay) + 1f;
        _burstAt = at;
        int counted = System.Math.Clamp(claimed, System.Math.Max(0, SvmMath.Trunc(_burst) - 1), K.OwnerBurstMost);
        if (counted != claimed) OwnerCallGuard.Refuse(this, OwnerCheck.ShotBurst);
        return counted;
    }
}
