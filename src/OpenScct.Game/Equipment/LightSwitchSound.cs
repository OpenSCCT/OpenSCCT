using System.Runtime.CompilerServices;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;

namespace OpenScct.Game.Equipment;

/// <summary>The click of the merc's torch and laser. OpenSCCT plays it only for the merc who switches.</summary>
internal static class LightSwitchSound
{
    /// <summary>Two switches closer together than this count as one.</summary>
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
        // Played on the merc's own controller, which the server sends to nobody (NetHearSound). A remote merc's machine
        // has already clicked. Bots have no speakers.
        if (light.OwnerPawn?.Controller is PlayerController { IsRemotePlayer: false } owner && SGoggle.OwnerHearsVision(owner))
            owner.PlaySound(sound, ESoundSlot.SLOT_None, 1f, false, K.LightSwitchSoundRadius);
    }
}
