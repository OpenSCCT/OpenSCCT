using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.GameFlow;

/// <summary>
/// Calls from the game flow (spec/game) into inventory, input, camera, HUD and voice. <see cref="GameFlowPortsLocal"/>
/// is the default.
/// </summary>
public interface IGameFlowPorts
{
    /// <summary>SBasePawn.UpdateInventory then AddDefaultGadgets for the game mode (inventory spec).</summary>
    void AddDefaultInventory(SBasePawn Pawn, EGameMode Mode);

    void DeleteAllInventory(SBasePawn Pawn);

    /// <summary>SGoggle.ResetVisionMode on the controller's goggles.</summary>
    void ResetVisionMode(SPlayerController PC);

    /// <summary>SPlayerController.CountPoisonDrain (damage spec).</summary>
    void CountPoisonDrain(SPlayerController PC);

    /// <summary>
    /// The start of a spawn (SPlayerController.EnterStartState): camera, forced actions, HUD and weapon.
    /// </summary>
    void EnterStartState(SPlayerController PC, SBasePawn Pawn, bool bSpy);

    /// <summary>
    /// The death entry other areas own (s_Dead.BeginState). The state itself drops the disks and the hand item.
    /// </summary>
    void BeginDeath(SPlayerController PC);

    /// <summary>The owner's death screen effect off (SPlayerController s_Dead.EndState).</summary>
    void EndDeath(SPlayerController PC);

    /// <summary>SPlayerController.SpawnMagmaHud (offline matches).</summary>
    void SpawnMagmaHud(SPlayerController PC);

    /// <summary>SZoneTips.Touch for a zone tip whose cylinder holds the new pawn's start (tips spec).</summary>
    void ZoneTipTouch(SZoneTips Tip, Pawn Pawn);

    /// <summary>The idle animation of a pawn taken over on reconnect (Pawn.PlayWaiting).</summary>
    void PlayWaiting(Pawn Pawn);

    /// <summary>Pawn.PlayTeleportEffect: a noise for AI hearing at the spawn.</summary>
    void PlayTeleportEffect(Pawn Pawn, bool bOut, bool bSound);

    /// <summary>NativePlayerInput: turns the player's raw input into aForward, aTurn and the other axes.</summary>
    void NativePlayerInput(SPlayerController PC, float DeltaTime);

    /// <summary>SGameInfo.UpdateVoiceChatMuting (voice spec).</summary>
    void UpdateVoiceChatMuting(SGameInfo Game, bool bInit);

    /// <summary>GameInfo.HearVoiceChatter: mute or unmute one speaker for one listener.</summary>
    void HearVoiceChatter(SGameInfo Game, PlayerController Listener, PlayerController Speaker, bool Mute);
}

/// <summary>The <see cref="IGameFlowPorts"/> used when none is installed.</summary>
[Provenance(ProvenanceKind.Estimated, "Local stand-in for units of other areas")]
public sealed class GameFlowPortsLocal : IGameFlowPorts
{
    public static readonly GameFlowPortsLocal Instance = new();

    private GameFlowPortsLocal()
    {
    }

    public void AddDefaultInventory(SBasePawn Pawn, EGameMode Mode)
    {
    }

    public void DeleteAllInventory(SBasePawn Pawn)
    {
    }

    public void ResetVisionMode(SPlayerController PC)
    {
    }

    public void CountPoisonDrain(SPlayerController PC)
    {
    }

    public void EnterStartState(SPlayerController PC, SBasePawn Pawn, bool bSpy)
    {
    }

    public void BeginDeath(SPlayerController PC)
    {
    }

    public void EndDeath(SPlayerController PC)
    {
    }

    public void SpawnMagmaHud(SPlayerController PC)
    {
    }

    public void ZoneTipTouch(SZoneTips Tip, Pawn Pawn)
    {
    }

    public void PlayWaiting(Pawn Pawn)
    {
    }

    public void PlayTeleportEffect(Pawn Pawn, bool bOut, bool bSound)
    {
    }

    public void NativePlayerInput(SPlayerController PC, float DeltaTime)
    {
    }

    public void UpdateVoiceChatMuting(SGameInfo Game, bool bInit)
    {
    }

    public void HearVoiceChatter(SGameInfo Game, PlayerController Listener, PlayerController Speaker, bool Mute)
    {
    }
}

public static class GameFlowServices
{
    /// <summary>The level's game-flow ports, or the local stand-in.</summary>
    public static IGameFlowPorts Ports(Actor actor) => actor.XLevel.GetService<IGameFlowPorts>() ?? GameFlowPortsLocal.Instance;

    /// <summary>The level's game host, or the null host.</summary>
    public static IGameHost Host(Actor actor) => actor.XLevel.GetService<IGameHost>() ?? NullGameHost.Instance;
}
