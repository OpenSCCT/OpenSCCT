using OpenScct.Core;

namespace OpenScct.Game.SBase;

// Who has tapped whom (spec/game/voice-chat.md rules 11 to 13), for what bots write to their side (docs/AI.md, "Playing
// with people"). The voice relay has its own copy (OpenScct.Net VoiceRouting).
public partial class SPlayerController
{
    // The grabbing side's states from start to release. The original stops Hack Comm when a grab begins
    // (AskServerToGrabPawn, AskServerToGrabPawnFromLedge) and gives it back at the release (AskServerToUnGrabPawn).
    private static readonly Name[] HackCommStopStates =
    [
        new("s_GrabbingPlayer_Begin"), new("s_GrabbingPlayer_RealBegin"), new("s_Grabbing_GotoPosition"),
        new("s_Grabbing_UncrouchForGrab"), new("s_Grabbing_GoToPosToFreeGuy"), new("s_GrabbingPlayer"),
        new("s_GrabbingFromLedge_Begin"), new("s_GrabbingFromLedge_Go"),
    ];

    /// <summary>Grabbing or holding somebody stops hacked comms until the release.</summary>
    public bool GrabStopsHackComms()
    {
        foreach (Name state in HackCommStopStates)
            if (IsInState(state)) return true;
        return false;
    }

    /// <summary>
    /// Server: whether this player reads the team text of <paramref name="speaker"/>, a bot of the other side. The
    /// speaker must be tagged or under this player's scope or binoculars, with both on their feet, nobody held and
    /// hacking allowed by the voice mode.
    /// The Hack Comm key is not needed: a bot writes a line every few seconds, so the key would be held for nothing.
    /// </summary>
    public bool ReadsHackedComms(SPlayerController speaker)
    {
        System.ArgumentNullException.ThrowIfNull(speaker);
        if (PlayerReplicationInfo is not { bOnlySpectator: false, Team.TeamIndex: var side } || !CanHackEnemyComs() ||
            SBPawn is not { Health: > 0, bLyingOnGround: false, bDeleteMe: false } own ||
            speaker.SBPawn is not { Health: > 0, bLyingOnGround: false, bDeleteMe: false } other || own.SPawnType == other.SPawnType) return false;
        bool tagged = other.bSpyBulletOn && other.iTeamSpying == side;
        return (tagged || ReferenceEquals(VoiceChatTargetPC, speaker) && ReferenceEquals(ValidatedVoiceChatTarget(), speaker)) && !GrabStopsHackComms();
    }
}
