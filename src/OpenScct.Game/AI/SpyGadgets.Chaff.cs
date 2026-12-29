using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Provenance;
using EK = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.AI;

/// <summary>The chaff thrown at a beam, a motion sensor or a laser mine. <see cref="SpySecurity"/> decides when.</summary>
public sealed partial class SpyGadgets
{
    private SBasicGamePlayObject? _device;
    private bool _onTheRun;
    private FVector _landing;

    /// <summary>Chaffs dropped at the feet for a device.</summary>
    public int ChaffsDropped { get; private set; }

    /// <summary>Chaffs fired from the gun at a device farther on.</summary>
    public int ChaffsFired { get; private set; }

    private bool ChaffReady(float now, out int slot, out SGadChaffeGrenade? chaff)
    {
        slot = -1;
        chaff = null;
        return _act == SpyGadgetAct.None && _bot.Pawn is SPawnAttaque { Health: > 0, bStickyShocking: false, WeaponLoaded: 0, bWeaponTransit: false, Physics: EPhysics.PHYS_Walking } spy &&
            _bot.Difficulty.GadgetUse >= SpyGadgetK.MinGadgetUse && _bot.Controller.iDontUpdatePadInput == 0 && _bot.TeamPlay.Goal == TeamGoal.None &&
            _bot.TeamPlay.OrderRequester is null && (slot = Slot(spy, out chaff)) >= 0 && Ready(chaff!, now);
    }

    /// <summary>A quick chaff can go now. An endless supply counts as below zero.</summary>
    internal bool QuickChaffReady(float now, out int charges)
    {
        bool ready = ChaffReady(now, out _, out SGadChaffeGrenade? chaff) && QuickReady(now);
        charges = chaff?.Charge ?? 0;
        return ready;
    }

    internal bool AimedChaffReady(float now) => now >= _nextChaff && ChaffReady(now, out _, out _);

    internal void DropChaff(SBasicGamePlayObject device, bool onTheRun, float now)
    {
        if (!ChaffReady(now, out int slot, out SGadChaffeGrenade? chaff)) return;
        StartQuick(SpyGadgetAct.Chaff, slot, chaff!, null, now);
        _device = device;
        _onTheRun = onTheRun;
    }

    /// <summary><paramref name="crossing"/>: where the route goes through the coverage.</summary>
    internal void FireChaff(SBasicGamePlayObject device, FVector crossing, float now)
    {
        if (!ChaffReady(now, out int slot, out SGadChaffeGrenade? chaff)) return;
        StartAimed(SpyGadgetAct.Chaff, slot, chaff!, null, crossing, now);
        _device = device;
    }

    /// <summary>The chaff for a device is out of his hand: the beam is waited for, not shot at.</summary>
    private void CountChaff()
    {
        if (_bot.Brain is not SpyAi brain || _bot.Pawn is not { } spy) return;
        float now = _bot.World.Now;
        bool quick = _step == Step.Quick;
        if (quick) brain.Security.ChaffOut(NavFollower.Feet(spy), now + 0.8f, _device);
        if (_device is null) return;
        if (quick) ChaffsDropped++;
        else
        {
            ChaffsFired++;
            brain.Security.ChaffOut(_landing, now + SpyGadgetK.ChaffFuse + 0.3f, _device);
        }

        _bot.Events.Add(now, $"chaff {(quick ? "dropped" : "fired")} for {_device.GetType().Name}");
    }

    /// <summary>
    /// The view that puts a chaff to rest within reach of the device: at the emitter, at the floor under it or at the
    /// place where the route crosses, whichever comes to rest nearest to the emitter.
    /// </summary>
    internal bool AimChaff(SBasePawn spy, SBasicGamePlayObject device, FVector crossing, out FRotator view, out FVector landing)
    {
        view = default;
        landing = default;
        float best = SpySecurity.ChaffReach * SpySecurity.ChaffReach;
        FVector floor = crossing - new FVector(0f, 0f, AiK.SpyCrouchHeight);
        bool found = false;
        for (int i = 0; i < 3; i++)
        {
            FVector at = i switch
            {
                0 => floor,
                1 => new FVector(device.Location.X, device.Location.Y, floor.Z),
                _ => device.Location,
            };
            if (!ThrowView(spy, at, out FRotator tried)) continue;
            FVector rest = Fly(spy, tried);
            float off = (rest - device.Location).SizeSquared();
            if (off >= best) continue;
            best = off;
            view = tried;
            landing = rest;
            found = true;
        }

        return found;
    }

    /// <summary>The view for the low arc from the pistol's muzzle, whose pitch follows only a share of the view's.</summary>
    private static bool ThrowView(SBasePawn spy, FVector at, out FRotator view)
    {
        FVector to = at - AiSight.Eye(spy);
        view = new FRotator(0, to.Rotation().Yaw, 0);
        float offset = spy.bIsCrouched ? CombatNatives.SpyPistolCrouchedPitchOffset : CombatNatives.SpyPistolStandingPitchOffset;
        for (int i = 0; i < 2; i++)
        {
            to = at - CombatNatives.SpyPistolCoords(spy, view).Origin;
            float x = MathF.Sqrt(to.X * to.X + to.Y * to.Y);
            const float s = SpyGadgetK.ThrowSpeed, g = SpyGadgetK.GrenadeGravity;
            float disc = s * s * s * s - g * (g * x * x + 2f * to.Z * s * s);
            if (disc < 0f || x < 1f) return false;
            float pitch = SvmMath.Atan((s * s - MathF.Sqrt(disc)) / (g * x)) * (32768f / MathF.PI);
            view = new FRotator((int)((pitch - offset) / CombatNatives.SpyPistolPitchShare), to.Rotation().Yaw, 0);
        }

        return Math.Abs(Wrap(view.Pitch)) < 12000;
    }

    /// <summary>Where a chaff thrown at full strength along <paramref name="view"/> is when its fuse has burnt down.</summary>
    private FVector Fly(SBasePawn spy, FRotator view)
    {
        FCoords muzzle = CombatNatives.SpyPistolCoords(spy, view);
        FVector way = muzzle.XAxis;
        FVector at = muzzle.Origin + way * EK.SpyThrowForward;
        FVector speed = way * SpyGadgetK.ThrowSpeed;
        const float dt = 0.05f;
        for (float t = 0f; t < SpyGadgetK.ChaffFuse; t += dt)
        {
            FVector next = at + speed * dt - new FVector(0f, 0f, 0.5f * SpyGadgetK.GrenadeGravity * dt * dt);
            speed -= new FVector(0f, 0f, SpyGadgetK.GrenadeGravity * dt);
            if (!GadgetWorld.Line(spy, next, at, GadgetWorld.SightFlags, out FCheckResult hit))
            {
                at = next;
                continue;
            }

            at = hit.Location + hit.Normal * 2f;
            speed = (speed - hit.Normal * (2f * (speed | hit.Normal))) * SpyGadgetK.ChaffRebound;
            if (speed.SizeSquared() < 60f * 60f && hit.Normal.Z > 0.7f) break;
        }

        return at;
    }
}
