using System;
using Godot;

namespace OpenScctGame.Audio;

/// <summary>Gets generator playback with native ownership that lasts through the mixer's asynchronous stop.</summary>
public static class GeneratorPlayback
{
    public static AudioStreamGeneratorPlayback Get(AudioStreamPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Stream is not AudioStreamGenerator generator)
            throw new ArgumentException("The player must have a generator stream.", nameof(player));

        var playback = (AudioStreamGeneratorPlayback)player.GetStreamPlayback();
        // Godot 4.7.2's playback keeps a raw generator pointer, and Stop() queues a last fade mix. Without this
        // reference the generator can be freed while the audio thread still reads it. There is no cycle: the generator
        // does not refer back.
        using Variant owner = Variant.From(generator);
        playback.SetMeta("_openscct_generator", owner);
        return playback;
    }
}
