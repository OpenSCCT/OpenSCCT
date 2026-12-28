using OpenScct.Core;
using OpenScct.Game.Combat;
using OpenScct.Game.Equipment;
using OpenScct.Provenance;
using K = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.SBase;

/// <summary>
/// The server's own estimate of a remote spy's battery (OpenSCCT; spec/equipment/spy-energy.md, "Server checks"). The
/// battery itself stays with the owner, as in the original. This copy follows the same spending and refill on the
/// server's clock and may run well below empty before it acts, so the owner's real one always runs out first.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "OpenSCCT server checks; the original never tests a remote spy's energy")]
public partial class SPawnAttaque
{
    private float _serverBattery = float.NaN;
    private float _serverBatteryAt;

    /// <summary>What the server thinks is left; below 0 inside the slack.</summary>
    internal float ServerBattery => float.IsNaN(_serverBattery) ? EnergyLevelMax : _serverBattery;

    /// <summary>One server tick: the cloak spends, a visible suit refills (SpyEnergy.ComputeEnergyLevel).</summary>
    internal void TickServerBattery()
    {
        if (Controller is not SPlayerController { IsRemotePlayer: true })
        {
            return;
        }

        float now = OwnerCallGuard.Now(this);
        float dt = float.IsNaN(_serverBattery) ? 0f : SvmMath.Max(0f, now - _serverBatteryAt);
        _serverBatteryAt = now;
        if (DesiredGlassEffect != 0)
        {
            _serverBattery = ServerBattery - dt * GlassEffectEnergyUsePerTick;
            if (_serverBattery < -K.OwnerBatterySlack)
            {
                OwnerCallGuard.Refuse(this, OwnerCheck.Cloak);
                PawnVision.SetDesiredGlassValue(this, 0, K.CloakForcedOff);
            }
        }
        else
        {
            // The owner's gauge waits for the end of the fade. The server does not, and it refills faster, so whatever
            // a slow machine or a stall made the two differ by is gone again before the next use.
            _serverBattery = SvmMath.Min(EnergyLevelMax, ServerBattery + dt * EnergyRefillAmount * K.OwnerBatteryRefill);
        }
    }

    /// <summary>A shot: false when the battery cannot have paid for it.</summary>
    internal bool SpendServerBattery(int amount)
    {
        if (ServerBattery - amount < -K.OwnerBatterySlack)
        {
            return false;
        }

        _serverBattery = ServerBattery - amount;
        XLevel.GetService<IOwnerCallWatch>()?.Measured(OwnerCheck.ShotBattery, -_serverBattery);
        return true;
    }
}
