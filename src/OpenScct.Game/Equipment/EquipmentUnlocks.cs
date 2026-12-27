using System;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Game.Svm;

namespace OpenScct.Game.Equipment;

/// <summary>Shared gear-picker and authority checks for the added spy gadgets.</summary>
public static class EquipmentUnlocks
{
    public static int RequiredLevel(string? path) =>
        string.Equals(path, MineHackGadget.ClassPath, StringComparison.OrdinalIgnoreCase) ? 5 :
        string.Equals(path, CloneGadget.ClassPath, StringComparison.OrdinalIgnoreCase) ? 10 : 0;

    public static bool LevelAllows(string? path, int level, bool unrestricted) =>
        unrestricted || Math.Max(1, level) >= RequiredLevel(path);

    /// <summary>The levels are a player's rewards: a bot has none and may carry whatever the host gives it.</summary>
    public static bool Available(PlayerController? pc, string? path) =>
        LevelAllows(path, (pc?.PlayerReplicationInfo?.SvmRank ?? 0) & 255,
            pc is not null && (pc.Player is AI.AiViewport || pc.Level.NetMode == ENetMode.NM_Standalone ||
            pc.PlayerReplicationInfo?.SvmSidearmsUnrestricted == true || Modes.PracticeRules.IsOn(pc)));
}
