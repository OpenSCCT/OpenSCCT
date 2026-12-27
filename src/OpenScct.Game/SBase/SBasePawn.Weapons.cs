namespace OpenScct.Game.SBase;

public partial class SBasePawn
{
    public SWeapon? LastBulletWeapon;
    public SWeapon? PrimaryWeapon;

    // Replicated by servers up to 0.8.172 for attachments and carried pistols. Never written here, but part of the
    // network layout (RetiredGunActors.cs, RetiredSidearmActors.cs).
    public int PrimaryAttachmentMask;
    public MercSidearm? SidearmWeapon;
    public int ActiveWeaponSlot;
    public bool WeaponSwitching;
}
