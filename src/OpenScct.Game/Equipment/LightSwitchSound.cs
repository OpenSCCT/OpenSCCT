using System.Runtime.CompilerServices;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;

namespace OpenScct.Game.Equipment;

/// <summary>
/// The click of the merc's torch and laser (an OpenSCCT choice). Only the merc who switches hears it: in the original it
/// carries to everybody near, team mates and spies. Going from one light to the other switches two lights in the same
/// moment, which the original plays as two clicks on top of each other. Here a merc clicks once.
/// </summary>
internal static class LightSwitchSound
{
    /// <summary>Two switches closer together than this are one movement of the merc's hand.</summary>
    private const float OneClickSeconds = 0.1f;

    private sealed class LastClick
    {
        public float At = float.NegativeInfinity;
    }

    private static readonly ConditionalWeakTable<Actor, LastClick> s_last = new();

    public static void Play(SGadget light, AssetRef sound)
    {
        float now = light.Level.TimeSeconds;
        LastClick last = s_last.GetOrCreateValue(light.OwnerPawn ?? (Actor)light);
        if (now >= last.At && now - last.At < OneClickSeconds)
        {
            return;
        }

        last.At = now;
        // Played on his own controller, which the server sends to nobody (NetHearSound), as the vision sounds are. A remote
        // merc's machine has clicked when he asked for the switch. A bot has no speakers.
        if (light.OwnerPawn?.Controller is PlayerController { IsRemotePlayer: false } owner && SGoggle.OwnerHearsVision(owner))
            owner.PlaySound(sound, ESoundSlot.SLOT_None, 1f, false, K.LightSwitchSoundRadius);
    }
}
