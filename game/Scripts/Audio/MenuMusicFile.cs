using System;
using System.Buffers.Binary;
using System.IO;

namespace OpenScctGame.Audio;

/// <summary>What a music file holds, from its first bytes.</summary>
public enum MenuMusicKind
{
    None,
    Ogg,
    Mp3,
    Wav,
}

/// <summary>
/// The player's own menu music file (the <c>menu_music_file</c> setting, docs/AUDIO.md "Your own menu music"). This part
/// reads the file and checks it without Godot. <see cref="OwnMenuMusic"/> decodes the bytes.
/// </summary>
public static class MenuMusicFile
{
    /// <summary>A whole file is held in memory while the menus play it.</summary>
    public const long MaxBytes = 200L * 1024 * 1024;

    public const string NotFound = "The music file was not found.";
    public const string NotReadable = "The music file could not be opened.";
    public const string TooLarge = "The music file is too large. The limit is 200 MB.";
    public const string NotMusic = "This file is not OGG, MP3 or WAV music.";
    public const string Damaged = "The music file is damaged or has a format the game cannot play.";

    /// <summary>The file's bytes, or null with a <paramref name="problem"/> the player can read.</summary>
    public static byte[]? Read(string path, out MenuMusicKind kind, out string problem)
    {
        kind = MenuMusicKind.None;
        problem = "";
        byte[] bytes;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                problem = NotFound;
                return null;
            }

            if (info.Length > MaxBytes)
            {
                problem = TooLarge;
                return null;
            }

            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            problem = NotReadable;
            return null;
        }

        kind = KindOf(bytes);
        if (kind == MenuMusicKind.None)
        {
            problem = NotMusic;
            return null;
        }

        if (kind != MenuMusicKind.Wav) return bytes;
        ClampLastChunk(bytes);
        return WavChunks.WithoutEmptySampler(bytes);
    }

    /// <summary>The kind by content. The file's name does not matter.</summary>
    public static MenuMusicKind KindOf(ReadOnlySpan<byte> file)
    {
        if (file.StartsWith("OggS"u8)) return MenuMusicKind.Ogg;
        if (file.Length >= 12 && file.StartsWith("RIFF"u8) && file[8..].StartsWith("WAVE"u8)) return MenuMusicKind.Wav;
        if (file.StartsWith("ID3"u8)) return MenuMusicKind.Mp3;

        // An MPEG layer III frame header: 11 sync bits, a known version, layer III.
        return file.Length >= 4 && file[0] == 0xFF && (file[1] & 0xE0) == 0xE0 && (file[1] & 0x18) != 0x08 && (file[1] & 0x06) == 0x02
            ? MenuMusicKind.Mp3
            : MenuMusicKind.None;
    }

    /// <summary>
    /// Recorders that stop early leave a chunk size past the end of the file. Godot's loader would ask for that much
    /// memory, so the size becomes what is there.
    /// </summary>
    internal static void ClampLastChunk(byte[] wav)
    {
        long at = 12;
        while (at + 8 <= wav.Length)
        {
            Span<byte> field = wav.AsSpan((int)at + 4, 4);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(field);
            long left = wav.Length - at - 8;
            if (size > left)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(field, (uint)left);
                return;
            }

            at += 8 + size + (size & 1);
        }
    }
}
