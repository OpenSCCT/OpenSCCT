using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace OpenScctGame.Hud;

/// <summary>
/// The name a player reads for a map's LocationName. A few maps carry their makers' working names
/// ("Lobby2ndGauche"). Those come from <see cref="Table"/>, checked against the map itself; a map the table does not
/// know goes through <see cref="Tidy"/>. The simulation keeps the raw names.
/// </summary>
public static class LocationNames
{
    /// <summary>
    /// (map folder, name in the map) to the shown name. River Mall's three zones were identified by position: the later
    /// River Mall editions (RiveD, RiveE) hold the same zones at the same coordinates as "Merc Spawn Vent",
    /// "2nd Floor Lobby" and "Parking Lifts", and both "Gauche" zones lie on the left of the strategic map.
    /// </summary>
    private static readonly Dictionary<(string Map, string Raw), string> Table = Build(
        (["Map12", "RiveP"], "VentiloSpawnMerc", "Mercenary spawn vent"),
        (["Map12", "RiveP"], "Lobby2ndGauche", "Upper lobby, left wing"),
        (["Map12", "RiveP"], "ParkingLiftsGauche", "Parking lifts, left side"),
        (["TSP21", "TSP22"], "ZONE_OBJECTIF", "Objective area"),
        (["KrauU"], "1st Floor Bathoom", "1st Floor Bathroom"),
        (["KrauU"], "2nd Floor Bathoom", "2nd Floor Bathroom"));

    /// <summary>French words the maps' makers used in identifiers.</summary>
    private static readonly Dictionary<string, string> French = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gauche"] = "left", ["droite"] = "right", ["droit"] = "right", ["haut"] = "upper", ["bas"] = "lower",
        ["milieu"] = "middle", ["centre"] = "centre", ["nord"] = "north", ["sud"] = "south", ["est"] = "east", ["ouest"] = "west",
        ["ventilo"] = "vent", ["ventil"] = "vent", ["couloir"] = "corridor", ["ascenseur"] = "lift", ["escalier"] = "stairs",
        ["escaliers"] = "stairs", ["salle"] = "room", ["cuisine"] = "kitchen", ["toit"] = "roof", ["entree"] = "entrance",
        ["sortie"] = "exit", ["bureau"] = "office", ["bureaux"] = "offices", ["objectif"] = "objective", ["exterieur"] = "outside",
        ["interieur"] = "inside", ["etage"] = "floor", ["sol"] = "ground", ["egout"] = "sewer", ["egouts"] = "sewers",
        ["merc"] = "mercenary",
    };

    /// <summary>Words that only say the thing is a region.</summary>
    private static readonly HashSet<string> Noise = new(StringComparer.OrdinalIgnoreCase) { "zone", "zoneinfo", "volume", "area" };

    private static readonly HashSet<string> Sides = new(StringComparer.Ordinal)
        { "left", "right", "upper", "lower", "middle", "north", "south", "east", "west" };

    /// <summary>The shown name of <paramref name="raw"/> on <paramref name="map"/> (its folder name, or null when unknown).</summary>
    public static string Readable(string? map, string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        return map is not null && Table.TryGetValue((map.ToUpperInvariant(), raw.Trim()), out string? name) ? name : Tidy(raw);
    }

    /// <summary>
    /// A readable form of any map's name. A name with spaces is its maker's own wording and only loses stray
    /// spaces. One written as an identifier is split into words, French words become English, a floor number
    /// becomes "2nd floor" and a side goes last: "2fGauche" gives "2nd floor, left".
    /// </summary>
    public static string Tidy(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        string[] parts = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string trimmed = string.Join(' ', parts);
        if (parts.Length != 1 || !IsIdentifier(trimmed)) return trimmed;

        var words = new List<string>();
        var sides = new List<string>();
        foreach (string piece in Words(trimmed))
        {
            string word = Floor(piece) ?? (French.TryGetValue(piece, out string? english) ? english
                : IsAcronym(piece, trimmed) ? piece : piece.ToLowerInvariant());
            if (Noise.Contains(piece)) continue;
            (Sides.Contains(word) ? sides : words).Add(word);
        }

        string text = string.Join(' ', words);
        if (sides.Count > 0) text = text.Length == 0 ? string.Join(' ', sides) : text + ", " + string.Join(' ', sides);
        return text.Length == 0 ? trimmed : char.ToUpperInvariant(text[0]) + text[1..];
    }

    /// <summary>One word that holds an underscore, a digit next to a letter, a capital inside, or is a known French word.</summary>
    private static bool IsIdentifier(string name)
    {
        if (name.Contains('.', StringComparison.Ordinal) || name.Contains('-', StringComparison.Ordinal)) return false;
        if (French.ContainsKey(name)) return true;
        if (name.StartsWith("Mc", StringComparison.Ordinal)) return false;
        for (int i = 1; i < name.Length; i++)
        {
            if (name[i] == '_' || (char.IsUpper(name[i]) && (char.IsLower(name[i - 1]) ||
                    (char.IsUpper(name[i - 1]) && i + 1 < name.Length && char.IsLower(name[i + 1])))) ||
                char.IsDigit(name[i]) != char.IsDigit(name[i - 1])) return true;
        }

        return false;
    }

    private static List<string> Words(string name)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            bool next = word.Length > 0 && (c == '_' ||
                (char.IsUpper(c) && (char.IsLower(name[i - 1]) || (char.IsUpper(name[i - 1]) && i + 1 < name.Length && char.IsLower(name[i + 1])))) ||
                (char.IsDigit(c) && char.IsLetter(name[i - 1])) ||
                (char.IsLetter(c) && char.IsDigit(name[i - 1]) && !Ordinal(name, i)));
            if (next)
            {
                words.Add(word.ToString());
                word.Clear();
            }

            if (c != '_') word.Append(c);
        }

        if (word.Length > 0) words.Add(word.ToString());
        return words;
    }

    /// <summary>Whether the letters at <paramref name="at"/>, after a digit, are "st", "nd", "rd", "th", "f" or "e" on their own.</summary>
    private static bool Ordinal(string name, int at)
    {
        int end = at;
        while (end < name.Length && char.IsLower(name[end])) end++;
        if (end == at && char.IsUpper(name[at])) end = at + 1;
        return name[at..end].ToUpperInvariant() is "ST" or "ND" or "RD" or "TH" or "F" or "E" &&
            (end == name.Length || !char.IsLower(name[end]));
    }

    private static string? Floor(string word)
    {
        int digits = 0;
        while (digits < word.Length && char.IsDigit(word[digits])) digits++;
        if (digits == 0 || digits == word.Length || digits > 2) return null;
        int n = int.Parse(word[..digits], CultureInfo.InvariantCulture);
        string suffix = word[digits..].ToUpperInvariant();
        string end = (n % 100) is >= 11 and <= 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return suffix switch
        {
            "F" => string.Create(CultureInfo.InvariantCulture, $"{n}{end} floor"),
            "ST" or "ND" or "RD" or "TH" or "E" => string.Create(CultureInfo.InvariantCulture, $"{n}{end}"),
            _ => null,
        };
    }

    /// <summary>A short all-capitals word stays as it is, unless the whole name is in capitals.</summary>
    private static bool IsAcronym(string word, string name) => word.Length is >= 2 and <= 4 && word == word.ToUpperInvariant() &&
        name != name.ToUpperInvariant();

    private static Dictionary<(string, string), string> Build(params (string[] Maps, string Raw, string Shown)[] rows)
    {
        var table = new Dictionary<(string, string), string>();
        foreach ((string[] maps, string raw, string shown) in rows)
        {
            foreach (string map in maps) table[(map.ToUpperInvariant(), raw)] = shown;
        }

        return table;
    }
}
