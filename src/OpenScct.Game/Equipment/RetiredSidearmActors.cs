using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

// The network shape of the carried pistols of releases up to 0.8.172, and nothing else. No game code spawns these
// classes. They stay registered so the protocol hash is unchanged, older servers that still hand out pistols can be
// joined, and older replays play. They have no model or sound of their own: a pistol is drawn as the merc's primary
// gun, or as the original rifle where that is unknown (spec/additions/retired-weapons.md).

namespace OpenScct.Game.Equipment
{
    /// <summary>The inventory item of a carried pistol. It never was selectable.</summary>
    public sealed class SidearmCarry : SGadget
    {
        public int Kind;
        public SidearmCarry() { bActivatable = false; Charge = 0; }
        public override void Use(float value) { }
        public override bool CanUseGadget() => false;
    }
}

namespace OpenScct.Game.SBase
{
    /// <summary>A carried pistol received from an older server or replay.</summary>
    public sealed class MercSidearm : SWeaponDefense
    {
        public int Kind;
        public SRateOfFireMode SidearmFireMode = SRateOfFireMode.ROF_Auto;
        public bool AimRequested;
    }

    /// <summary>Its third-person part. It keeps the original rifle's mesh.</summary>
    public sealed class MercSidearmDummy : SWeaponDefenseDummy
    {
        public int Kind;
    }
}
