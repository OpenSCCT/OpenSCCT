using OpenScct.Core.Uc;

namespace OpenScct.Game.Equipment;

/// <summary>
/// The player's chosen gear, read on their machine when the server asks for their kit (spec/additions/gear-change.md).
/// Without one the side's fixed kit is used.
/// </summary>
public interface ILoadoutSource
{
    /// <summary>The side's gadget slots (spy when <paramref name="Spy"/>), None for an empty slot.</summary>
    ClassRef[] Gadgets(bool Spy);

    ClassRef Weapon(bool Spy);
}
