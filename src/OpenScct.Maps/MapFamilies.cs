using System;

namespace OpenScct.Maps;

/// <summary>The families players know maps by, told from a map's code and name. Every map list uses these rules.</summary>
public static class MapFamilies
{
    /// <summary>The Double Agent maps' group, as <see cref="ContentIndex.ListedCategory(string, string, string)"/> gives it.</summary>
    public const string DoubleAgent = "scda";

    /// <summary>A map from Splinter Cell: Double Agent (<c>SCDA_BLKG1</c>).</summary>
    public static bool IsDoubleAgent(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return code.StartsWith("SCDA_", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// An enhanced map: its code ends in a capital E after a small letter (<c>AquaE</c>, <c>OffsE</c>), or its name
    /// starts with Enhanced or Enh (<c>CineS</c> is Enhanced Cinema Sabotage). A code all in capitals says nothing.
    /// </summary>
    public static bool IsEnhanced(string code, string? name)
    {
        ArgumentNullException.ThrowIfNull(code);
        return (code.Length > 1 && code[^1] == 'E' && char.IsLower(code[^2])) || HasEnhancedPrefix(name);
    }

    private static bool HasEnhancedPrefix(string? name)
    {
        string trimmed = (name ?? string.Empty).TrimStart();
        return StartsWithWord(trimmed, "Enhanced") || StartsWithWord(trimmed, "Enh");
    }

    private static bool StartsWithWord(string name, string word) =>
        name.StartsWith(word, StringComparison.OrdinalIgnoreCase) &&
        (name.Length == word.Length || !char.IsLetterOrDigit(name[word.Length]));
}
