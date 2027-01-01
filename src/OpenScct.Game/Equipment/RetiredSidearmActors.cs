using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

// The carried pistols of releases up to 0.8.172 (spec/additions/retired-weapons.md). Nothing spawns these classes. They
// stay registered to keep the protocol hash, older servers and older replays working.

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
