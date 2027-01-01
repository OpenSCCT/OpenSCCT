using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Net.Voice;

namespace OpenScct.Server.Online;

/// <summary>
/// The stock special cases of voice routing read from the SBase port (spec/game/voice-chat.md rules 8 to 14): the lobby
/// team-only switch (<c>bTeamVoiceOnly</c>), the merc's binocular voice target (<c>VoiceChatTargetPC</c>), the Hack
/// Comm key (<c>bSpecialsChat</c>), spy bullet tags (<c>bSpyBulletOn</c>, <c>iTeamSpying</c>), grab talk
/// (<c>bVoiceComWhenGrabbing</c>) and downed chat partners (<c>PCChattingWith</c>). All of it is the server's copy of
/// the controller, so a client only asks and the server decides. Install it on
/// <see cref="NetDriverVoiceDirectory.Links"/>.
/// </summary>
public sealed class SessionVoiceLinks : IVoiceLinkSource
{
    private static readonly Name NAME_s_GrabbingPlayer = new("s_GrabbingPlayer");

    public void ReadLinks(PlayerController controller, ref VoiceMember member)
    {
        if (controller is not SPlayerController pc)
        {
            return;
        }

        member.TeamVoiceOnly = pc.bTeamVoiceOnly;
        member.VoiceTarget = TalkerOf(pc.ValidatedVoiceChatTarget());
        bool grabbing = pc.IsInState(NAME_s_GrabbingPlayer);
        // Auto hack (bAutoHackComms, an OpenSCCT addition) counts as the key held, for hacked comms only.
        member.HackCommKey = (pc.bSpecialsChat > 0 || pc.bAutoHackComms) && !pc.GrabStopsHackComms();
        if (grabbing && pc.bVoiceComWhenGrabbing && pc.SPawnType == PawnType.SPAWNOFFENSE && pc.SBPawn?.m_AttackTarget?.Controller is SPlayerController held)
        {
            member.GrabTalkWith = TalkerOf(held);
        }

        if (pc.SBPawn is { bSpyBulletOn: true } pawn && pawn.iTeamSpying >= 0f)
        {
            member.SpiedByTeam = (int)pawn.iTeamSpying;
        }

        member.DownedChat0 = TalkerOf(pc.PCChattingWith[0]);
        member.DownedChat1 = TalkerOf(pc.PCChattingWith[1]);
        member.DownedChat2 = TalkerOf(pc.PCChattingWith[2]);
    }

    private static ushort TalkerOf(PlayerController? pc) => pc?.PlayerReplicationInfo is { } pri ? VoiceK.TalkerOf(pri.PlayerID) : (ushort)0;
}
