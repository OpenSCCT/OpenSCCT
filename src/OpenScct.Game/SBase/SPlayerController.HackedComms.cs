using OpenScct.Core;

namespace OpenScct.Game.SBase;

// Who has tapped whom (spec/game/voice-chat.md rules 11 to 13), for what the bots write to their own side (docs/AI.md,
// "Playing with people"). The voice relay asks its own copy of these rules (OpenScct.Net VoiceRouting).
public partial class SPlayerController
{
    // Every state of the grabbing side, from the start of a grab (a ledge grab too) to its release. The original stops
    // Hack Comm as soon as a grab begins (ServerHearSpybullets(true) in AskServerToGrabPawn and
    // AskServerToGrabPawnFromLedge) and gives it back at the release (AskServerToUnGrabPawn).
    private static readonly Name[] HackCommStopStates =
    [
        new("s_GrabbingPlayer_Begin"), new("s_GrabbingPlayer_RealBegin"), new("s_Grabbing_GotoPosition"),
        new("s_Grabbing_UncrouchForGrab"), new("s_Grabbing_GoToPosToFreeGuy"), new("s_GrabbingPlayer"),
        new("s_GrabbingFromLedge_Begin"), new("s_GrabbingFromLedge_Go"),
    ];

    /// <summary>He grabs or holds somebody, which stops hacked comms until the release.</summary>
    public bool GrabStopsHackComms()
    {
        foreach (Name state in HackCommStopStates)
            if (IsInState(state)) return true;
        return false;
    }

    /// <summary>
    /// Server: this player reads what <paramref name="speaker"/>, a bot of the other side, writes to its team. It holds
    /// where he could hear him: his side has tagged the speaker (a spy bullet or the merc laser) or his scope or
    /// binoculars rest on him, both are on their feet, he holds nobody, and the voice mode lets comms be hacked. The
    /// Hack Comm key is not asked for. The key opens a channel that is on all the time. A bot writes one line in several
    /// seconds, so a player would have to hold the key for nothing, and a text he missed is gone. The tag is the tap.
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
