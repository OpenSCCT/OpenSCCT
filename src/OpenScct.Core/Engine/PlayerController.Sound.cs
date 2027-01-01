using OpenScct.Core.Uc;
using OpenScct.Provenance;

namespace OpenScct.Core.Engine;

// Sound calls from the server to one player: ClientHearSound (spec/native/audio.md rule 5) and ClientPlaySound (rule
// 29). Both run on the player's own machine and raise the presentation event there.
public partial class PlayerController
{
    /// <summary>
    /// A server sound this player hears, marked <see cref="SimEvent.Heard"/>. It plays at the actor when that is
    /// relevant here, else at <paramref name="SoundLocation"/>. <paramref name="Parameters"/> holds the volume and
    /// pitch in thousandths and the radius (0 is heard as 80). <paramref name="Id"/> is ActorIndex x 16 + Slot x 2 +
    /// bNoOverride. <paramref name="BoneIdx"/> is ignored: our server has no skeleton to number bones and sends 0.
    /// </summary>
    [UcNative("APlayerController::execClientHearSound", Exe = 0x10a22ee0, Editor = 0x11189020)]
    [PortOf("nat:Engine.PlayerController.ClientHearSound", Spec = "spec/native/audio.md#actor-natives")]
    public void ClientHearSound(Actor? Actor, int Id, AssetRef S, FVector SoundLocation, FVector Parameters, bool Attenuate,
        int BoneIdx = 0)
    {
        if (S.IsNone || XLevel is null)
        {
            return;
        }

        Actor? source = Actor is { bDeleteMe: false } ? Actor : null;
        XLevel.World.Events.Add(new SimEvent
        {
            Kind = SimEventKind.PlaySound,
            ActorId = source?.ActorId ?? 0,
            What = new Name(S.Path),
            Location = source?.Location ?? SoundLocation,
            Rotation = source?.Rotation ?? default,
            Slot = (Id >> 1) & 7,
            NoOverride = (Id & 1) != 0,
            Volume = Parameters.X / SoundK.HearParameterScale,
            Radius = Parameters.Y == 0f ? SoundK.HearRadiusForZero : Parameters.Y,
            Pitch = Parameters.Z / SoundK.HearParameterScale,
            NoAttenuate = !Attenuate,
            Heard = true,
            Flat = !Attenuate && source is not null && ReferenceEquals(source, ViewTarget ?? this),
        });
    }

    /// <summary>
    /// An interface sound for this player, unattenuated at the view target. Volume 0.9 or, with
    /// <paramref name="bVolumeControl"/>, <paramref name="inAtten"/> clamped to [0, 1].
    /// </summary>
    [Uc("Engine.PlayerController.ClientPlaySound", Sha1 = "b7f1b9e6c512047383671164ab280ab13b5cae4b")]
    [PortOf("uc:Engine.PlayerController:ClientPlaySound", Spec = "spec/native/audio.md#controller-sound-calls")]
    public virtual void ClientPlaySound(AssetRef ASound, bool bVolumeControl = false, float inAtten = 0f,
        ESoundSlot Slot = ESoundSlot.SLOT_None)
    {
        // A bot has no speakers. Played unattenuated at its pawn, the sound would go to every player.
        if (Player is IHeadlessPlayer)
        {
            return;
        }

        float atten = SoundK.ClientPlaySoundVolume;
        if (bVolumeControl)
        {
            atten = System.Math.Clamp(inAtten, 0f, 1f);
        }

        // PlayerController.PostBeginPlay, which makes the controller its own view target, is not ported. Fall back to
        // the controller.
        (ViewTarget ?? this).PlaySound(ASound, Slot, atten, Attenuate: false);
    }

    /// <summary>
    /// The server's music for this player. Without a transition the song plays once as an interface sound (volume 1,
    /// SLOT_Talk). Otherwise it fades in over 3 s as the music and is kept in <see cref="Song"/> and
    /// <see cref="Transition"/>.
    /// </summary>
    [Uc("Engine.PlayerController.ClientSetMusic", Sha1 = "f26ba03876a39d1222fb6cb117a283c13e06f969")]
    [PortOf("uc:Engine.PlayerController:ClientSetMusic", Spec = "spec/native/audio.md#controller-sound-calls")]
    public virtual void ClientSetMusic(AssetRef NewSong, EMusicTransition NewTransition)
    {
        if (NewTransition == EMusicTransition.MTRAN_None)
        {
            ClientPlaySound(NewSong, true, 1f, ESoundSlot.SLOT_Talk);
            return;
        }

        PlayMusic(NewSong, SoundK.MusicFadeSeconds);
        Song = NewSong;
        Transition = NewTransition;
    }
}