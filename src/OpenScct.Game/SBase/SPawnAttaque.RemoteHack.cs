using OpenScct.Core.Engine;
using OpenScct.Game.Objectives;

namespace OpenScct.Game.SBase;

public partial class SPawnAttaque
{
    /// <summary>
    /// The terminal or panel this spy hacks from a distance, from raising the unit to lowering it
    /// (<see cref="RemoteHacking"/>). Set by the server and replicated to everyone.
    /// </summary>
    public Actor? RemoteHackTarget;

    /// <summary>The server's notes on it.</summary>
    internal RemoteHackRun RemoteHack;

    /// <summary>How far the unit is up (0 to 1), and the time its hand has typed. Presentation only (<see cref="Animation.RemoteHackPose"/>).</summary>
    public float RemoteHackBlend, RemoteHackTyping;

    /// <summary>The target last shown, kept while the arms go down.</summary>
    public Actor? RemoteHackShown;

    /// <summary>What this machine shows the spy hacking: its own player's request counts before the server's answer.</summary>
    public Actor? RemoteHackSeen => Controller is SPlayerController pc ? pc.OwnRemoteHack(this) : RemoteHackTarget;
}
