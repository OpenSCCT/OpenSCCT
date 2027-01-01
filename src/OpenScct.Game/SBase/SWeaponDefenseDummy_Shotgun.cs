using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

/// <summary>SBase.SWeaponDefenseDummy_Shotgun: the third-person shotgun (spec/equipment/merc-guns.md).</summary>
public partial class SWeaponDefenseDummy_Shotgun
{
    /// <summary>Plays the muzzle effects only. Pellet marks come from the weapon's own traces.</summary>
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT pellet impacts share authoritative trace geometry")]
    private protected override void TickMuzzle() => base.TickMuzzle();

    /// <summary>Legacy entry point; impact geometry is supplied by the weapon's pellet traces.</summary>
    public void SpawnImpacts(bool bTrace)
    {
    }
}
