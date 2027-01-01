namespace OpenScct.Core.Engine;

/// <summary>Engine.PlayerReplicationInfo: per-player state every client sees. Only the core fields so far.</summary>
public partial class PlayerReplicationInfo : ReplicationInfo
{
    public string PlayerName = string.Empty;
    public string CharacterName = string.Empty;
    public int PlayerID;
    public int TeamID;
    public float Score;
    public int Kills;
    public int Deaths;
    public int Ping;

    /// <summary>Lives left in modes with limited respawns.</summary>
    public int NumLives;
    public bool bOutOfLives;
    public bool bIsSpectator;
    public bool bOnlySpectator;
    public bool bReadyToPlay;

    /// <summary>
    /// OpenSCCT: the player's cosmetic look (OpenScct.Net.Cosmetics.CosmeticLook, low and high halves), which the
    /// server takes from the checked <c>?SvmLook=</c> login option.
    /// </summary>
    public int SvmLookLow;

    public int SvmLookHigh;
    public int SvmLookExtraLow;
    public int SvmLookExtraHigh;
    public long SvmLookExtra => ((long)SvmLookExtraHigh << 32) | (uint)SvmLookExtraLow;

    /// <summary>The look as one value.</summary>
    public long SvmLook => ((long)SvmLookHigh << 32) | (uint)SvmLookLow;

    /// <summary>
    /// OpenSCCT: level, prestige and title (packed OpenScct.Net.Cosmetics.PlayerRank), which the server takes from the
    /// checked <c>?SvmRank=</c> login option. 0 for guests and bots.
    /// </summary>
    public int SvmRank;
    public bool SvmSidearmsUnrestricted;
}
