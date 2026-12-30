using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace OpenScct.Server.Online;

/// <summary>What a shared code held: its presets, what was left out of them, or why it could not be read (then there are none).</summary>
public sealed record SessionPresetCodeResult(IReadOnlyList<SessionPreset> Presets, IReadOnlyList<string> Notes, string? Problem);

/// <summary>
/// Session presets as text to share (docs/MENUS.md, "Session presets"), built like <see cref="BotProfileCode"/>:
/// <c>SCCTRECIPE1-</c>, base64, and a full stop that shows the code is whole. The bytes are a checksum and the deflated
/// presets (<see cref="SessionPreset.ToText"/>) one after another. The same text is the content of a <c>.scctrecipe</c> file.
/// A code comes from anyone, so its size is limited before and after inflating, and every value is checked. A map's name in
/// it is only looked up among the installed maps. Nothing in it is ever opened or run.
/// </summary>
public static class SessionPresetCode
{
    public const string FileExtension = "scctrecipe";

    /// <summary>The longest text or file that is looked at, in characters or bytes.</summary>
    public const int MaxLength = 256 * 1024;

    private const int Version = 1;
    private const int MaxInflated = 1024 * 1024;
    private const int ChecksumBytes = 4;
    private const string Mark = "SCCTRECIPE";
    private const string Damaged = "This code is damaged. Copy it again.";

    public static string Encode(IEnumerable<SessionPreset> presets)
    {
        ArgumentNullException.ThrowIfNull(presets);
        byte[] text = Encoding.UTF8.GetBytes(string.Join('\n', presets.Select(p => p.ToText())));
        using var packed = new MemoryStream();
        packed.Write(Checksum(text));
        using (var deflate = new DeflateStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            deflate.Write(text);
        }

        return Mark + Version.ToString(CultureInfo.InvariantCulture) + "-" + Convert.ToBase64String(packed.ToArray()).TrimEnd('=') + ".";
    }

    /// <summary>Whether a text seems to hold a code, for offering what is on the clipboard.</summary>
    public static bool IsIn(string? text) => text is { Length: <= MaxLength } && text.Contains(Mark, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads every code in a text, whatever stands around them.</summary>
    public static SessionPresetCodeResult Decode(string? text)
    {
        text ??= string.Empty;
        if (text.Length > MaxLength) return Fail("This is too long to be a session preset code.");
        var presets = new List<SessionPreset>();
        var notes = new List<string>();
        int codes = 0;
        for (int at = 0; (at = text.IndexOf(Mark, at, StringComparison.OrdinalIgnoreCase)) >= 0;)
        {
            at += Mark.Length;
            int digits = at;
            while (at < text.Length && char.IsAsciiDigit(text[at])) at++;
            if (at == digits || at == text.Length || text[at] != '-') continue; // Only the word, as in a file's name.
            codes++;
            if (!int.TryParse(text.AsSpan(digits, at - digits), NumberStyles.None, CultureInfo.InvariantCulture, out int version) || version > Version)
                return Fail("This code is from a newer version of the game. Update OpenSCCT to use it.");
            int end = text.IndexOf('.', ++at);
            if (end < 0) return Fail("Part of the code is missing. Copy all of it, up to the full stop at its end.");
            string? problem = version == Version ? Read(text[at..end], presets, notes) : Damaged;
            if (problem is not null) return Fail(problem);
            at = end;
        }

        if (codes == 0) return Fail("There is no session preset code here. A code starts with " + Mark + Version.ToString(CultureInfo.InvariantCulture) + "-.");
        return presets.Count == 0 ? Fail("This code holds no presets this version can use.") : new(presets, notes, null);
    }

    private static SessionPresetCodeResult Fail(string problem) => new([], [], problem);

    private static string? Read(string code, List<SessionPreset> presets, List<string> notes)
    {
        code = string.Concat(code.Where(c => !char.IsWhiteSpace(c))); // A chat or a mail may have broken the line.
        byte[] packed = new byte[code.Length];
        if (!Convert.TryFromBase64String(code + new string('=', (4 - (code.Length % 4)) % 4), packed, out int length) || length <= ChecksumBytes) return Damaged;
        if (Inflate(packed.AsSpan(ChecksumBytes, length - ChecksumBytes).ToArray()) is not { } text || !packed.AsSpan(0, ChecksumBytes).SequenceEqual(Checksum(text))) return Damaged;

        // A title starts the next preset.
        string[] each = ("\n" + Encoding.UTF8.GetString(text)).Split("\ntitle ").Skip(1).Select(p => "title " + p).ToArray();
        if (presets.Count + each.Length > SessionPresetLibrary.MaxPresets)
            return "This holds more than " + SessionPresetLibrary.MaxPresets.ToString(CultureInfo.InvariantCulture) + " presets.";
        int unusable = 0;
        foreach (string one in each)
        {
            if (SessionPreset.Parse(one, notes) is { } preset) presets.Add(preset);
            else unusable++;
        }

        if (unusable > 0) notes.Add(unusable == 1 ? "One preset could not be read." : unusable.ToString(CultureInfo.InvariantCulture) + " presets could not be read.");
        return null;
    }

    private static byte[]? Inflate(byte[] packed)
    {
        try
        {
            using var inflate = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress);
            byte[] text = new byte[MaxInflated + 1];
            int length = inflate.ReadAtLeast(text, text.Length, throwOnEndOfStream: false);
            return length > MaxInflated ? null : text[..length];
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static byte[] Checksum(byte[] text) => SHA256.HashData(text)[..ChecksumBytes];
}
