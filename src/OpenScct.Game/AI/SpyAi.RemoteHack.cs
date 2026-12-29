using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>
/// Hacking from a distance (docs/REMOTE-HACKING.md). The spy walks to the terminal as always and stops on the way as soon as
/// a place will do: near enough for full speed, or farther off in the dark while a merc is about the terminal.
/// </summary>
public sealed partial class SpyAi
{
    private float _remoteLookAt = -1f;

    /// <summary>The spy has the unit up.</summary>
    private bool HackingRemotely => Pawn is SPawnAttaque { RemoteHackTarget: not null };

    /// <summary>The way to the terminal ends here: it can be hacked from this place.</summary>
    private bool RemotePlace(SComputerObjectiveTrigger terminal, float now)
    {
        if (!RemoteHacking.On(Pc) || now < _remoteLookAt || Follower.ActiveLink >= 0 || !RemoteHacking.CanHoldUnit(Pc) ||
            Pawn.Physics != EPhysics.PHYS_Walking || !RemoteHacking.CanHack(terminal, Pc))
        {
            return false;
        }

        _remoteLookAt = now + 0.2f;
        float d = (terminal.Location - Pawn.Location).Size();
        bool dark = World.LightOn(Pawn, AiSight.Eye(Pawn)) < SpyAiK.DimLight;
        float reach = RemoteHacking.Zones[MercBelievedAt(terminal.Location, 700f) && dark ? 1 : 0];
        // A lit place is only good enough when there is not much way left to a better one.
        if (d > (dark ? reach : reach * 0.6f) - 20f)
        {
            return false;
        }

        FRotator view = (RemoteHacking.PointOf(terminal) - AiSight.Eye(Pawn)).Rotation();
        return RemoteHacking.Sees(Pawn, view, terminal);
    }

    /// <summary>Looks at the terminal in hand, crouched, for as long as it is hacked from a distance.</summary>
    private void AimUnit(ref AiPlan plan)
    {
        if (_target is not null && RemoteHacking.On(Pc))
        {
            LookAt(RemoteHacking.PointOf(_target), ref plan);
            plan.Crouched = true;
        }
    }

    /// <summary>Puts the unit away: the spy has something else to do.</summary>
    private void DropUnit()
    {
        if (HackingRemotely)
        {
            Pc.AskRemoteHack(null);
        }
    }
}
