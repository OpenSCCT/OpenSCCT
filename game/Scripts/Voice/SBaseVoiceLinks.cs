using OpenScct.Core.Engine;
using OpenScct.Net.Voice;
using OpenScct.Server.Online;

namespace OpenScctGame.Voice;

/// <summary>
/// The stock special cases of voice routing (spec/game/voice-chat.md rules 8 to 14), for the voice smoke and
/// <see cref="VoiceHosting"/>. The rules themselves are in <see cref="SessionVoiceLinks"/>.
/// </summary>
public sealed class SBaseVoiceLinks : IVoiceLinkSource
{
    private readonly SessionVoiceLinks _links = new();

    public void ReadLinks(PlayerController controller, ref VoiceMember member) => _links.ReadLinks(controller, ref member);
}
