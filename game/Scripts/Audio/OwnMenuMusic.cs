using System;
using System.Threading.Tasks;
using Godot;

namespace OpenScctGame.Audio;

/// <summary>
/// Turns the player's own menu music file into a looping stream. Reading and decoding run on a worker thread, so a large
/// file costs the menus no frame. Nothing here throws: a file that cannot play gives a problem text.
/// </summary>
public static class OwnMenuMusic
{
    /// <summary>A loaded file: the stream, or null and why.</summary>
    public sealed record Loaded(string Path, AudioStream? Stream, string Problem);

    private static volatile Loaded? _last;

    /// <summary>What is wrong with a file: empty when it plays, null when it was not tried yet.</summary>
    public static string? ProblemOf(string path) => _last is { } last && last.Path == path ? last.Problem : null;

    public static Task<Loaded> LoadAsync(string path) => Task.Run(() => Load(path));

    public static Loaded Load(string path)
    {
        Loaded result;
        try
        {
            AudioStream? stream = MenuMusicFile.Read(path, out MenuMusicKind kind, out string problem) is { } bytes ? Decode(bytes, kind) : null;
            result = new Loaded(path, stream, stream is null && problem.Length == 0 ? MenuMusicFile.Damaged : problem);
        }
        catch (Exception)
        {
            result = new Loaded(path, null, MenuMusicFile.Damaged);
        }

        _last = result with { Stream = null };
        return result;
    }

    private static AudioStream? Decode(byte[] bytes, MenuMusicKind kind)
    {
        AudioStream? stream = null;
        switch (kind)
        {
            case MenuMusicKind.Ogg when AudioStreamOggVorbis.LoadFromBuffer(bytes) is { } ogg:
                ogg.Loop = true;
                stream = ogg;
                break;
            case MenuMusicKind.Mp3 when AudioStreamMP3.LoadFromBuffer(bytes) is { } mp3:
                mp3.Loop = true;
                stream = mp3;
                break;
            case MenuMusicKind.Wav when AudioStreamWav.LoadFromBuffer(bytes) is { MixRate: > 0 } wav:
                wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
                wav.LoopBegin = 0;
                wav.LoopEnd = (int)Math.Round(wav.GetLength() * wav.MixRate);
                stream = wav;
                break;
        }

        return stream is not null && stream.GetLength() is > 0.0 and < double.PositiveInfinity ? stream : null;
    }
}
