using System;
using System.Text.RegularExpressions;

namespace OpenScct.Core.Uc;

/// <summary>
/// Corrects spelling mistakes of the original English text as it is read, so older converted content gets them too.
/// Lists only whole words that no other language of the game has. Never use it on names of functions, properties or
/// assets.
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
