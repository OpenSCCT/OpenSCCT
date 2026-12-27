using System;
using System.Text.RegularExpressions;

namespace OpenScct.Core.Uc;

/// <summary>
/// Spelling mistakes of the original English text, corrected where the text is read, so content converted earlier gets
/// them too. Only whole words no other language of the game has are listed: the French, Spanish and Italian texts spell
/// theirs differently and stay as they are. Never use it on names of functions, properties or assets.
/// </summary>
public static partial class TextCorrections
{
    [GeneratedRegex(@"\bdesactivated\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Desactivated();

    /// <summary><paramref name="text"/> with the known mistakes corrected, each word keeping its capitals.</summary>
    public static string Apply(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Contains("desactivated", StringComparison.OrdinalIgnoreCase)
            ? Desactivated().Replace(text, static m => m.Value.Remove(2, 1))
            : text;
    }
}
