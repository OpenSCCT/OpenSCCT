using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.Movement;
using OpenScct.Provenance;
using K = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.SBase;

// Voice eavesdropping (spec/game/voice-chat.md rules 12 to 14): the Hack Comm key, grab talk and the voice trace of
// scope and binoculars. The original changes mutes at each event. Here the relay
// (OpenScct.Server.Online.SessionVoiceLinks) routes from bSpecialsChat, bVoiceComWhenGrabbing and VoiceChatTargetPC, so
// only those are set.
public partial class SPlayerController
{
    private static readonly Name VNAME_ReplicateSpecialsChatOnServer = new("ReplicateSpecialsChatOnServer");
    private static readonly Name VNAME_ServerSetAutoHackComms = new("ServerSetAutoHackComms");
    private static readonly Name VNAME_ServerSetVoiceChatTarget = new("ServerSetVoiceChatTarget");
    private static readonly Name VNAME_ServerClearVoiceChatTarget = new("ServerClearVoiceChatTarget");
    private static readonly Name VNAME_ServerSetVoiceComWhenGrabbing = new("ServerSetVoiceComWhenGrabbing");
    private static readonly Name VNAME_ClientSetVoiceChatMode = new("ClientSetVoiceChatMode");
    private static readonly Name VNAME_ServerGetVoiceChatters = new("ServerGetVoiceChatters");

    /// <summary>
    /// Server: a spy holding a merc holds the Hack Comm key. The original mutes and unmutes at once. Here the voice
    /// links read this flag.
    /// </summary>
    public bool bVoiceComWhenGrabbing;

    /// <summary>
    /// OpenSCCT: auto hack, as if the Hack Comm key were held for rule 13. Grab talk and downed chat still need the
    /// key. The owner chooses it and the voice links read the server's copy (<see cref="ServerSetAutoHackComms"/>).
    /// </summary>
    public bool bAutoHackComms;

    /// <summary>Owner: the auto hack choice the server was last told.</summary>
    private bool _autoHackCommsSent;

    /// <summary>A state's VoiceChatButtonToggle (s_GrabbingPlayer: grab talk).</summary>
    public interface IVoiceChatButtonToggle
    {
        void VoiceChatButtonToggle(SPlayerController self, bool bActivate);
    }

    public void eventVoiceChatButtonToggle(bool bActivate)
    {
        if (StateNode is IVoiceChatButtonToggle s)
        {
            s.VoiceChatButtonToggle(this, bActivate);
        }
        else
        {
            VoiceChatButtonToggle(bActivate);
        }
    }

    /// <summary>Sends a changed Hack Comm key to the server. Runs in the owner's PlayerTick after the move.</summary>
    [Uc("SBase.SPlayerController.UpdateSpecialsChat", Sha1 = "5a7d50aae5bd6bfd238b66c4196d241e8b76c327")]
    [PortOf("uc:SBase.SPlayerController:UpdateSpecialsChat", Spec = "spec/game/voice-chat.md#rules")]
    public void UpdateSpecialsChat(bool bForce = false)
    {
        if (bForce || bSpecialsChat != OldbSpecialsChat)
        {
            eventVoiceChatButtonToggle(bSpecialsChat >= 1);
            ReplicateSpecialsChatOnServer(bSpecialsChat);
        }

        OldbSpecialsChat = bSpecialsChat;
        if (bAutoHackComms != _autoHackCommsSent)
        {
            _autoHackCommsSent = bAutoHackComms;
            ServerSetAutoHackComms(bAutoHackComms);
        }
    }

    /// <summary>Owner to server: auto hack was switched on or off (an OpenSCCT addition).</summary>
    public void ServerSetAutoHackComms(bool bActivate)
    {
        if (Role < ENetRole.ROLE_Authority)
        {
            CombatNet.ServerCall(this, new CombatCall(VNAME_ServerSetAutoHackComms) { Bool1 = bActivate });
            return;
        }

        bAutoHackComms = bActivate;
    }

    /// <summary>
    /// The original asks the server to hear the tagged enemies here (ServerHearSpybullets). The voice links need only
    /// the key, which <see cref="ReplicateSpecialsChatOnServer"/> sends (rule 13).
    /// </summary>
    [Uc("SBase.SPlayerController.VoiceChatButtonToggle", Sha1 = "dfe87d15a2ce346d4ff7d5e3a7ab34f29af8209a")]
    [PortOf("uc:SBase.SPlayerController:VoiceChatButtonToggle", Spec = "spec/game/voice-chat.md#rules")]
    [PortOf("uc:SBase.SPlayerController:ServerHearSpybullets", Spec = "spec/game/voice-chat.md#rules")]
    public void VoiceChatButtonToggle(bool bActivate)
    {
    }

    /// <summary>Owner to server: the Hack Comm key's state.</summary>
    [Uc("SBase.SPlayerController.ReplicateSpecialsChatOnServer", Sha1 = "32ea1fbfb1ff2fcda704587b677941eda60e433e")]
    [PortOf("uc:SBase.SPlayerController:ReplicateSpecialsChatOnServer", Spec = "spec/game/voice-chat.md#rules")]
    public void ReplicateSpecialsChatOnServer(byte val)
    {
        if (Role < ENetRole.ROLE_Authority)
        {
            CombatNet.ServerCall(this, new CombatCall(VNAME_ReplicateSpecialsChatOnServer) { Int1 = val });
            return;
        }

        bSpecialsChat = val;
    }

    /// <summary>
    /// Owner to server: asks for the match's voice mode, which the GRI never replicates. The server also sends it at
    /// PostLogin and when the host changes it. Not ported: the chatter id list and UpdateVoiceChatMuting, which the
    /// voice relay does not need.
    /// </summary>
    [Uc("SBase.SPlayerController.ServerGetVoiceChatters", Sha1 = "50f35671750d24ace89ab791aace2a54040ee24c")]
    [PortOf("uc:SBase.SPlayerController:ServerGetVoiceChatters", Spec = "spec/game/voice-chat.md#network")]
    public void ServerGetVoiceChatters(PlayerController? Player)
    {
        if (Role < ENetRole.ROLE_Authority)
        {
            GameHost.ServerCall(this, new GameCall(VNAME_ServerGetVoiceChatters) { Actor = this });
            return;
        }

        if (Level.NetMode is ENetMode.NM_DedicatedServer or ENetMode.NM_ListenServer && GameReplicationInfo is { } gri)
        {
            ClientSetVoiceChatMode(gri.VoiceChatMode);
        }
    }

    /// <summary>
    /// Server to client: the match's voice mode. Team mode turns the downed chat off (distance 0). Kept until the
    /// client has its GRI.
    /// </summary>
    [Uc("SBase.SPlayerController.ClientSetVoiceChatMode", Sha1 = "5887e40ab30f295077b3c10e100162df286096cb")]
    [PortOf("uc:SBase.SPlayerController:ClientSetVoiceChatMode", Spec = "spec/game/voice-chat.md#network")]
    public void ClientSetVoiceChatMode(EVoiceChatMode _mode)
    {
        if (IsRemotePlayer)
        {
            GameHost.ClientCall(this, new GameCall(VNAME_ClientSetVoiceChatMode) { Int = (int)_mode });
            return;
        }

        if (GameReplicationInfo is { } gri)
        {
            gri.VoiceChatMode = _mode;
            _pendingVoiceChatMode = null;
        }
        else
        {
            _pendingVoiceChatMode = _mode;
        }

        fDistToTalkWhenOnGround = _mode == EVoiceChatMode.VCM_Team ? 0f : VoiceDefaultDistToTalkWhenOnGround;
    }

    /// <summary>Client, each tick: once the GRI is there, applies an early voice mode and asks for it once.</summary>
    private void ApplyPendingVoiceChatMode()
    {
        if (GameReplicationInfo is not { } gri)
        {
            return;
        }

        if (_pendingVoiceChatMode is { } mode)
        {
            gri.VoiceChatMode = mode;
            _pendingVoiceChatMode = null;
        }

        if (!_askedVoiceChatMode && Player is UViewport)
        {
            _askedVoiceChatMode = true;
            ServerGetVoiceChatters(this);
        }
    }

    private EVoiceChatMode? _pendingVoiceChatMode;
    private bool _askedVoiceChatMode;

    [Provenance(ProvenanceKind.Decoded, "SBase.u SPlayerController defaults fDistToTalkWhenOnGround")]
    private const float VoiceDefaultDistToTalkWhenOnGround = 300f;

    /// <summary>Voice routing happens on a dedicated or listen server with a game.</summary>
    [Uc("SBase.SPlayerController.CanRouteVoice", Sha1 = "bd282dd30c892c01c36cef346dd273f8aca93dc8")]
    [PortOf("uc:SBase.SPlayerController:CanRouteVoice", Spec = "spec/game/voice-chat.md#network")]
    public bool CanRouteVoice() =>
        Level.Game is not null && Level.NetMode is ENetMode.NM_DedicatedServer or ENetMode.NM_ListenServer;

    /// <summary>
    /// Owner to server: the trace found an enemy, now heard one way (rule 12). The server checks side and reach, so a
    /// client cannot pick any enemy to listen to.
    /// </summary>
    [Uc("SBase.SPlayerController.ServerSetVoiceChatTarget", Sha1 = "f4b887dd70a54577811fd25cb5976a9685f045f3")]
    [PortOf("uc:SBase.SPlayerController:ServerSetVoiceChatTarget", Spec = "spec/game/voice-chat.md#rules")]
    public void ServerSetVoiceChatTarget(Pawn? P)
    {
        if (Role < ENetRole.ROLE_Authority)
        {
            CombatNet.ServerCall(this, new CombatCall(VNAME_ServerSetVoiceChatTarget) { Actor1 = P });
            return;
        }

        ServerClearVoiceChatTarget();
        if (P?.Controller is not SPlayerController pc || !IsEligibleVoiceTarget(pc))
        {
            return;
        }

        VoiceChatTargetPC = pc;
    }

    /// <summary>The relay rechecks the current view and state before routing each voice packet.</summary>
    public PlayerController? ValidatedVoiceChatTarget()
    {
        if (VoiceChatTargetPC is not SPlayerController target || !IsEligibleVoiceTarget(target))
        {
            VoiceChatTargetPC = null;
        }

        return VoiceChatTargetPC;
    }

    private bool IsEligibleVoiceTarget(SPlayerController target)
    {
        if (Role != ENetRole.ROLE_Authority || !CanRouteVoice() || !CanHackEnemyComs() ||
            SBPawn is not { Health: > 0, bDeleteMe: false } own ||
            target.SBPawn is not { Health: > 0, bDeleteMe: false } other || target.bDeleteMe ||
            own.SPawnType == other.SPawnType ||
            !(own is SPawnAttaque ? IsInState(CNAME_s_Binoculars_Att) : IsInState("s_Binoculars_Def")))
        {
            return false;
        }

        // The owner only suggests a candidate. Check it with the server's view and collision. Zoom is local, so the
        // range keeps its tolerance.
        Rotation.GetAxes(out FVector direction, out _, out _);
        FVector eye = own.Location + CombatServices.Ports(this).EyePosition(own);
        Actor? hit = MovementNatives.Trace(this, out _, out _,
            eye + direction * (K.SpyBinoVoiceRange + K.VoiceTargetServerSlack),
            eye + direction * K.SpyBinoVoiceStart, true);
        return ReferenceEquals(hit, other);
    }

    /// <summary>Owner to server: the voice target is lost.</summary>
    [Uc("SBase.SPlayerController.ServerClearVoiceChatTarget", Sha1 = "b7edded6b58fe6aba6d84098a58ec335871a3964")]
    [PortOf("uc:SBase.SPlayerController:ServerClearVoiceChatTarget", Spec = "spec/game/voice-chat.md#rules")]
    public void ServerClearVoiceChatTarget()
    {
        if (Role < ENetRole.ROLE_Authority)
        {
            CombatNet.ServerCall(this, new CombatCall(VNAME_ServerClearVoiceChatTarget));
            return;
        }

        VoiceChatTargetPC = null;
    }

    /// <summary>
    /// Owner to server: the holding spy's Hack Comm key (rule 14). While down, spy and merc hear each other and the
    /// spy's own team does not hear the spy.
    /// </summary>
    [Uc("SBase.SPlayerController.ServerSetVoiceComWhenGrabbing", Sha1 = "59ace50b3d48842f45d3ae29ee835f69a9f30742")]
    [PortOf("uc:SBase.SPlayerController:ServerSetVoiceComWhenGrabbing", Spec = "spec/game/voice-chat.md#rules")]
    public void ServerSetVoiceComWhenGrabbing(bool bActivateCom)
    {
        if (Role < ENetRole.ROLE_Authority)
        {
            CombatNet.ServerCall(this, new CombatCall(VNAME_ServerSetVoiceComWhenGrabbing) { Bool1 = bActivateCom });
            return;
        }

        bVoiceComWhenGrabbing = bActivateCom && SPawnType == PawnType.SPAWNOFFENSE && SBPawn?.m_AttackTarget is not null;
    }

    /// <summary>
    /// The voice trace of the scope and the binoculars (rule 12), once per second of level time, from 50 uu ahead of
    /// the eyes to AudioZoomFactor x 6000. An enemy hit becomes the voice target when enemy comms are open. Anything
    /// else clears it. The audio zoom is not set here (SetAudioZoom, docs/VOICE.md).
    /// </summary>
    internal void BinocularVoiceTrace(SBasePawn pawn, FVector X, bool bSpyTarget)
    {
        int second = SvmMath.Trunc(Level.TimeSeconds);
        if (iDateCheckBinoculars == second)
        {
            return;
        }

        iDateCheckBinoculars = second;
        FVector eye = pawn.Location + CombatServices.Ports(this).EyePosition(pawn);
        Actor? hit = MovementNatives.Trace(this, out _, out _, eye + X * (AudioZoomFactor * K.SpyBinoVoiceRange),
            eye + X * K.SpyBinoVoiceStart, true);
        if (hit is null)
        {
            if (VoiceChatTarget is not null)
            {
                ClearBinocularVoiceTarget();
            }

            return;
        }

        if (ReferenceEquals(hit, VoiceChatTarget))
        {
            // An authoritative recheck may have cleared a stale target between the client's periodic traces.
            ServerSetVoiceChatTarget(hit as Pawn);
            return;
        }

        if (VoiceChatTarget is not null)
        {
            ClearBinocularVoiceTarget();
        }

        bool enemy = bSpyTarget ? hit is SPawnAttaque : hit is SPAWNDEFENSE;
        if (enemy && CanHackEnemyComs())
        {
            ClientPlaySound(Snd_VoiceHacking);
            VoiceChatTarget = hit;
            ServerSetVoiceChatTarget(hit as Pawn);
            bVoiceChatTargetSent = true;
        }
    }

    /// <summary>The trace's voice target dropped: the server told when it had been sent.</summary>
    internal void ClearBinocularVoiceTarget()
    {
        if (bVoiceChatTargetSent)
        {
            ServerClearVoiceChatTarget();
            bVoiceChatTargetSent = false;
        }

        VoiceChatTarget = null;
    }
}
