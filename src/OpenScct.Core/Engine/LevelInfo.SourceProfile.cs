namespace OpenScct.Core.Engine;

public partial class LevelInfo
{
    /// <summary>
    /// Set by the PS2 converter. The PS2 AActor::ShouldTrace does not apply the PC's pawn / bBlockPlayers gate to world
    /// geometry (SC3_ON.ELF 0x179040..0x179058). Stored in sim/gameplay.json, so it is part of the sim hash.
    /// </summary>
    public bool bPS2WorldGeometryTrace;
}
