namespace OpenScct.Game.SBase;

public partial class SBasePawn
{
    public SWeapon? LastBulletWeapon;
    public SWeapon? PrimaryWeapon;
    // A remote viewer may receive only the primary dummy, without its first-person actor.
    public int PrimaryAttachmentMask;

    // Replicated by servers up to 0.8.172 that hand out carried pistols. Never written here, but part of the network
    // layout (RetiredSidearmActors.cs).
    public MercSidearm? SidearmWeapon;
    public int ActiveWeaponSlot;
    public bool WeaponSwitching;
}
