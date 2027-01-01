using OpenScct.Core.Engine;
using OpenScct.Game.Objectives;

namespace OpenScct.Game.SBase;

public partial class SPawnAttaque
{
    /// <summary>What this spy is hacking remotely (<see cref="RemoteHacking"/>). Set by the server.</summary>
    public Actor? RemoteHackTarget;

    /// <summary>The server's notes on it.</summary>
    internal RemoteHackRun RemoteHack;

    /// <summary>How far the unit is up (0 to 1) and how long its hand has typed. Only for the picture.</summary>
    public float RemoteHackBlend, RemoteHackTyping;

    /// <summary>The target last shown, kept while the arms go down.</summary>
    public Actor? RemoteHackShown;

    /// <summary>What the spy is hacking as shown here. An own request counts before the server answers.</summary>
    public Actor? RemoteHackSeen => Controller is SPlayerController pc ? pc.OwnRemoteHack(this) : RemoteHackTarget;
}
