namespace OpenScct.Game.Equipment;

/// <summary>The numbers of the mid-round gear change (an OpenSCCT addition, spec/additions/gear-change.md).</summary>
public static class GearK
{
    /// <summary>Seconds after the spawn in which a new kit goes on at once, while nothing was used.</summary>
    public const float SwapWindowSeconds = 10f;

    /// <summary>How long (s) after the server asks for a kit it accepts the owner's spawn requests for it.</summary>
    public const float GrantSeconds = 30f;
}
