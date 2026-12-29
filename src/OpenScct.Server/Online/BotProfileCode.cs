using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace OpenScct.Server.Online;

/// <summary>What a shared code held: its profiles, what was left out of them, or why it could not be read (then there are none).</summary>
public sealed record BotProfileCodeResult(IReadOnlyList<SavedBotProfile> Profiles, IReadOnlyList<string> Notes, string? Problem);

/// <summary>
/// Bot profiles as text to share (docs/MENUS.md, "Bot profiles"): <c>SCCTBOT1-</c>, base64, and a full stop that shows
/// the code is whole. The bytes are a checksum and the deflated lines, one per profile: its title and
/// <see cref="BotProfile.ToText"/>. The same text is the content of a <c>.scctbots</c> file. A code comes from anyone,
/// so its size is limited before and after inflating, and every value goes through <see cref="BotProfile.Checked"/>.
/// It holds no paths, and nothing in it is ever opened or run.
/// </summary>
public static class BotProfileCode
{
    public const string FileExtension = "scctbots";

    /// <summary>The longest text or file that is looked at, in characters or bytes.</summary>
    public const int MaxLength = 256 * 1024;

    private const int Version = 1;
    private const int MaxInflated = 256 * 1024;
    private const int MaxLine = 1024;
    private const int ChecksumBytes = 4;
    private const string Mark = "SCCTBOT";

    public static string Encode(IEnumerable<SavedBotProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        byte[] text = Encoding.UTF8.GetBytes(string.Join('\n', profiles.Select(p => Uri.EscapeDataString(p.Title) + "|" + p.Bot.ToText())));
        using var packed = new MemoryStream();
        packed.Write(Checksum(text));
        using (var deflate = new DeflateStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            deflate.Write(text);
        }

        return Mark + Version.ToString(CultureInfo.InvariantCulture) + "-" + Convert.ToBase64String(packed.ToArray()).TrimEnd('=') + ".";
    }

    /// <summary>Whether a text seems to hold a code, for offering what is on the clipboard.</summary>
    public static bool IsIn(string? text) =>
        text is { Length: <= MaxLength } && text.Contains(Mark, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads every code in a text, whatever stands around them.</summary>
    public static BotProfileCodeResult Decode(string? text)
    {
        text ??= string.Empty;
        if (text.Length > MaxLength) return Fail("This is too long to be a bot profile code.");
        var profiles = new List<SavedBotProfile>();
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
            string? problem = version == Version ? Read(text[at..end], profiles, notes) : "This code is damaged. Copy it again.";
            if (problem is not null) return Fail(problem);
            at = end;
        }

        if (codes == 0) return Fail("There is no bot profile code here. A code starts with " + Mark + Version.ToString(CultureInfo.InvariantCulture) + "-.");
        return profiles.Count == 0 ? Fail("This code holds no profiles this version can use.") : new(profiles, notes, null);
    }

    private static BotProfileCodeResult Fail(string problem) => new([], [], problem);

    private static string? Read(string code, List<SavedBotProfile> profiles, List<string> notes)
    {
        const string damaged = "This code is damaged. Copy it again.";
        code = string.Concat(code.Where(c => !char.IsWhiteSpace(c))); // A chat or a mail may have broken the line.
        byte[] packed = new byte[code.Length];
        if (!Convert.TryFromBase64String(code + new string('=', (4 - (code.Length % 4)) % 4), packed, out int length) || length <= ChecksumBytes)
            return damaged;
        if (Inflate(packed.AsSpan(ChecksumBytes, length - ChecksumBytes).ToArray()) is not { } text || !packed.AsSpan(0, ChecksumBytes).SequenceEqual(Checksum(text)))
            return damaged;

        string[] lines = Encoding.UTF8.GetString(text).Split('\n');
        if (profiles.Count + lines.Length > BotProfileLibrary.MaxProfiles)
            return "This holds more than " + BotProfileLibrary.MaxProfiles.ToString(CultureInfo.InvariantCulture) + " profiles.";
        int unusable = 0;
        foreach (string line in lines)
        {
            int bar = line.IndexOf('|', StringComparison.Ordinal);
            if (line.Length > MaxLine || bar < 0 || BotProfile.Parse(line[(bar + 1)..]) is not { } bot)
            {
                unusable++;
                continue;
            }

            var profile = new SavedBotProfile(Uri.UnescapeDataString(line[..bar]), bot);
            profiles.Add(profile);
            if (Unknown(line[(bar + 1)..].Split(','), bot) is { Count: > 0 } unknown)
                notes.Add($"{profile.Title}: this version does not know its {Words(unknown)}. The usual ones are used.");
        }

        if (unusable > 0) notes.Add(unusable == 1 ? "One profile could not be read." : unusable.ToString(CultureInfo.InvariantCulture) + " profiles could not be read.");
        return null;
    }

    /// <summary>What <see cref="BotProfile.Checked"/> dropped, in words. The dropped text itself is never shown.</summary>
    private static List<string> Unknown(string[] fields, BotProfile bot)
    {
        var unknown = new List<string>();
        if (fields[2] != "-" && bot.Skill is null) unknown.Add("skill");
        if (fields[3] != "-" && bot.Style is null) unknown.Add("play style");
        if (fields[4] != bot.Look.ToHex()) unknown.Add("cosmetics");
        if (fields[5].Length > 0 && bot.Weapon.Length == 0) unknown.Add("weapon");
        if (fields[6].Length > 0 && fields[6].Split('+').Length > bot.Gadgets.Count) unknown.Add("gadgets");
        if (fields.Length > 8 && fields[8] != bot.Traits.ToText()) unknown.Add("traits");
        if (fields.Length > 9) unknown.Add("newer settings");
        return unknown;
    }

    private static string Words(List<string> words) =>
        words.Count == 1 ? words[0] : string.Join(", ", words.SkipLast(1)) + " and " + words[^1];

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
