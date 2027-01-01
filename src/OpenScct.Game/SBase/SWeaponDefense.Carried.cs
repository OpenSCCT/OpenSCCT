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
    private int _seenAmmoRevision;
    private bool _hasClientShotClock;
    private float _clientShotOrigin, _serverShotOrigin, _lastClientShotTime, _nextClientShotTime;
    // A reliable batch may recover one second of previously fired shots. The client's rate still has to
    // match the weapon, and its total clock advance may never run arbitrarily ahead of real server time.
    private const float MaximumShotClockLead = 1f;
    private CallAllowance _shots;
    private float _burst, _burstAt = float.MinValue;

    /// <summary>
    /// The laser bit of the attachments that releases up to 0.8.172 had. Their clients use the laser only when the gun
    /// says it carries one, so a server always says so. Nothing here reads the mask.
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
            if (_carriedReloadUntil > 0 && XLevel.WorldTimeSeconds >= _carriedReloadUntil)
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
    /// A remote owner's reload. It carries his shot count: shots can get lost on the way (a movement reset drops the
    /// calls behind it), and with an old count here he would go on taking them off his new magazine.
    /// </summary>
    public void ReceiveOwnerReload(int shots)
    {
        CatchUpShots(shots);
        RequestCarriedReload();
    }

    public void RequestCarriedReload()
    {
        if (Instigator is not SBasePawn pawn) return;
        if (Role < ENetRole.ROLE_Authority && OwnerPC is { } pc)
            CombatServices.Net(this).ServerCall(pc, new CombatCall(new Name("ReloadCarriedPrimary")) { Target = this, Int1 = ShotCounter });
        else if (CanUseOwnedWeapon(pawn) && _carriedReloadUntil <= 0 && ClipAmmo < ClipMaxAmmo && Ammo > ClipAmmo)
        {
            // The world's clock, as the test in TickCarriedAmmo: inside a movement command Level.TimeSeconds is the
            // owner's own clock, which would end the reload early or late by the difference.
            _carriedReloadUntil = System.Math.Max(XLevel.WorldTimeSeconds, _nextCarriedReload) + AuthoritativeReloadSeconds();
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
        if (_carriedReloadUntil - XLevel.WorldTimeSeconds > K.OwnerReloadLead) return OwnerCallGuard.Refuse(this, OwnerCheck.ShotReload);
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

        // The owner's clock may fall behind for good, which would let him bank an idle spell and spend it in one tick.
        // The server's own clock holds him to about a second of saved shots. That is a delayed batch, never a magazine.
        // The refill is a little faster than the gun, so an honest steady fire always saves up for the next delay.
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
    /// How far into a burst a remote owner's accepted shot is. The server counts the accepted shots by the same rule as
    /// NativeTickSWeaponDefense, at that rule's fastest decay. The owner's number stands when it is not lower than the
    /// count allows, because a higher one only spreads his own shots.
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
