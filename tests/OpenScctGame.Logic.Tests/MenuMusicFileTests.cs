using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using OpenScctGame.Audio;
using Xunit;

namespace OpenScctGame.Logic.Tests;

/// <summary>The player's own menu music file: a bad one gives a reason and never an error.</summary>
public sealed class MenuMusicFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("svm-music").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string Write(string name, byte[] bytes)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void AMissingOrUnusablePathIsNamed()
    {
        foreach (string path in new[] { Path.Combine(_dir, "gone.ogg"), _dir, "\0bad" })
        {
            Assert.Null(MenuMusicFile.Read(path, out MenuMusicKind kind, out string problem));
            Assert.Equal(MenuMusicKind.None, kind);
            Assert.NotEmpty(problem);
        }
    }

    [Fact]
    public void AFileInUseElsewhereIsNamed()
    {
        string path = Write("locked.ogg", "OggS"u8.ToArray());
        using FileStream hold = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Null(MenuMusicFile.Read(path, out _, out string problem));
        Assert.Equal(MenuMusicFile.NotReadable, problem);
    }

    [Theory]
    [InlineData("OggS....", MenuMusicKind.Ogg)]
    [InlineData("ID3\u0003....", MenuMusicKind.Mp3)]
    [InlineData("RIFF....WAVE", MenuMusicKind.Wav)]
    [InlineData("RIFF....AVI ", MenuMusicKind.None)]
    [InlineData("fLaC....", MenuMusicKind.None)]
    [InlineData("<html>", MenuMusicKind.None)]
    [InlineData("", MenuMusicKind.None)]
    public void TheContentTellsTheKindNotTheName(string start, MenuMusicKind expected)
    {
        byte[]? bytes = MenuMusicFile.Read(Write("song.mp3", Encoding.Latin1.GetBytes(start)), out MenuMusicKind kind, out string problem);
        Assert.Equal(expected, kind);
        Assert.Equal(expected == MenuMusicKind.None, bytes is null);
        Assert.Equal(expected == MenuMusicKind.None ? MenuMusicFile.NotMusic : "", problem);
    }

    [Fact]
    public void AnMp3WithoutTagsIsKnownByItsFirstFrame()
    {
        Assert.Equal(MenuMusicKind.Mp3, MenuMusicFile.KindOf([0xFF, 0xFB, 0x90, 0x64]));
        Assert.Equal(MenuMusicKind.None, MenuMusicFile.KindOf([0xFF, 0xF1, 0x50, 0x80]));   // AAC
        Assert.Equal(MenuMusicKind.None, MenuMusicFile.KindOf([0xFF, 0xD8, 0xFF, 0xE0]));   // JPEG
    }

    [Theory]
    [InlineData(uint.MaxValue)]
    [InlineData(64u)]
    public void AWaveThatClaimsMoreThanItHasIsCutToWhatIsThere(uint claimed)
    {
        byte[] wav = new byte[12 + 8 + 16 + 8 + 32];
        "RIFF"u8.CopyTo(wav);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
        wav[16] = 16;
        "data"u8.CopyTo(wav.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(40), claimed);
        byte[] read = Assert.IsType<byte[]>(MenuMusicFile.Read(Write("cut.wav", wav), out _, out _));
        Assert.Equal(32u, BinaryPrimitives.ReadUInt32LittleEndian(read.AsSpan(40)));
    }
}
