using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenScct.Core;

namespace OpenScct.Server.Online;

/// <summary>A map of a host's playlist and the mode it is played in.</summary>
public sealed record PlaylistEntry(string Map, EGameMode Mode)
{
    public const int MaxNameLength = 64;

    /// <summary>A name a map can have. It is only ever looked up among the installed maps, never opened as a path.</summary>
    public static bool IsMapName(string? map) =>
        map is { Length: > 0 and <= MaxNameLength } && !map.Any(c => char.IsControl(c) || c is '/' or '\\' or ':' or '?' or '|') && map.Trim('.', ' ') == map;

    public static bool IsMode(EGameMode mode) =>
        mode is >= EGameMode.GM_Extraction and <= EGameMode.GM_MercDeathMatch && LobbySetup.ModeName(mode) != LobbySetup.ModeName(EGameMode.GM_Undefined);

    public bool Is(string map, EGameMode mode) => Mode == mode && string.Equals(Map, map, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The maps a host plays one after another (docs/MAPS.md, "Playlists"), each with its mode. After a match or a series the
/// session goes to the next one. Immutable. An empty list is never on.
/// </summary>
public sealed class HostPlaylist : IEquatable<HostPlaylist>
{
    public const int MaxEntries = 100;

    private readonly PlaylistEntry[] _entries;

    public HostPlaylist(bool on, bool repeat, IEnumerable<PlaylistEntry> entries)
    {
        _entries = [.. entries.Where(e => PlaylistEntry.IsMapName(e.Map) && PlaylistEntry.IsMode(e.Mode)).Take(MaxEntries)];
        On = on && _entries.Length > 0;
        Repeat = repeat;
    }

    public static HostPlaylist Empty { get; } = new(false, true, []);

    /// <summary>Whether the session follows the list. A list that is off is kept for another time.</summary>
    public bool On { get; }

    /// <summary>After the last map the first one comes again.</summary>
    public bool Repeat { get; }

    public IReadOnlyList<PlaylistEntry> Entries => _entries;

    public bool IsFull => _entries.Length >= MaxEntries;

    public HostPlaylist Turned(bool on) => new(on, Repeat, _entries);

    public HostPlaylist Repeating(bool repeat) => new(On, repeat, _entries);

    public HostPlaylist With(IEnumerable<PlaylistEntry> entries) => new(On, Repeat, entries);

    /// <summary>Where the list has this map and mode, looking from <paramref name="from"/> on and then from the start, or -1.</summary>
    public int IndexOf(string map, EGameMode mode, int from = 0)
    {
        for (int i = 0; i < _entries.Length; i++)
        {
            int at = (Math.Clamp(from, 0, _entries.Length - 1) + i) % _entries.Length;
            if (_entries[at].Is(map, mode)) return at;
        }

        return -1;
    }

    /// <summary>
    /// The place <paramref name="by"/> steps from <paramref name="at"/> (-1: before the first), passing over the entries
    /// that cannot be played and adding them to <paramref name="skipped"/>. -1 when the list ends there.
    /// </summary>
    public int Step(int at, int by, Func<PlaylistEntry, bool>? playable = null, ICollection<PlaylistEntry>? skipped = null)
    {
        if (at < 0 && by < 0) at = _entries.Length;
        for (int tried = 0; tried < _entries.Length; tried++)
        {
            at += by;
            if (at < 0 || at >= _entries.Length)
            {
                if (!Repeat) return -1;
                at = ((at % _entries.Length) + _entries.Length) % _entries.Length;
            }

            if (playable?.Invoke(_entries[at]) ?? true) return at;
            skipped?.Add(_entries[at]);
        }

        return -1;
    }

    internal string EntriesText() => string.Concat(_entries.Select(e =>
        ";" + Uri.EscapeDataString(e.Map) + ":" + ((int)e.Mode).ToString(CultureInfo.InvariantCulture)));

    internal static IEnumerable<PlaylistEntry> ReadEntries(IEnumerable<string> fields)
    {
        foreach (string field in fields.Take(MaxEntries))
        {
            int colon = field.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0 && field.Length <= PlaylistEntry.MaxNameLength * 9 &&
                byte.TryParse(field.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out byte mode))
                yield return new(Uri.UnescapeDataString(field[..colon]), (EGameMode)mode);
        }
    }

    public bool Equals(HostPlaylist? other) => other is not null && On == other.On && Repeat == other.Repeat && _entries.SequenceEqual(other._entries);

    public override bool Equals(object? obj) => Equals(obj as HostPlaylist);

    public override int GetHashCode() => HashCode.Combine(On, Repeat, _entries.Length);
}

/// <summary>
/// How the session goes from map to map: with the host's own rules or each map's, and along which playlist. It is kept
/// apart from <see cref="LobbySetup"/> because the setup's line has no room for it. It travels as <c>plan</c> lines, which
/// versions before it ignore (docs/ONLINE.md, "Rotation").
/// </summary>
public sealed record SessionPlan(bool KeepRules, HostPlaylist Playlist)
{
    public const int MaxTextLength = 16 * 1024;

    /// <summary>What fits on a line beside its other fields.</summary>
    private const int LineText = 400;

    /// <summary>Players expect their rules to stay when they change the map.</summary>
    public static SessionPlan Default { get; } = new(true, HostPlaylist.Empty);

    /// <summary>Three switches (keep the rules, playlist on, repeat), then the maps: <c>101;SteeE:5;AquaE:4</c>.</summary>
    public string ToText() => (KeepRules ? "1" : "0") + (Playlist.On ? "1" : "0") + (Playlist.Repeat ? "1" : "0") + Playlist.EntriesText();

    /// <summary>Null for a text that is not a plan. Entries that make no sense are left out.</summary>
    public static SessionPlan? Parse(string? text)
    {
        if (text is not { Length: >= 3 and <= MaxTextLength }) return null;
        string[] fields = text.Split(';');
        string switches = fields[0];
        return switches.Length < 3 || switches.Any(c => c is not ('0' or '1')) ? null
            : new(switches[0] == '1', new HostPlaylist(switches[1] == '1', switches[2] == '1', HostPlaylist.ReadEntries(fields.Skip(1))));
    }

    /// <summary>The session lines of the plan: the place in the playlist, this part's number, how many there are, the text.</summary>
    internal IEnumerable<string> ToLines(int at)
    {
        string text = ToText();
        int parts = (text.Length + LineText - 1) / LineText;
        for (int part = 0; part < parts; part++)
            yield return SessionProtocol.Line("plan", at, part, parts, text.Substring(part * LineText, Math.Min(LineText, text.Length - (part * LineText))));
    }
}

/// <summary>Puts the lines of a <see cref="SessionPlan"/> together. A part that does not follow the last one starts over.</summary>
internal sealed class SessionPlanLines
{
    private readonly System.Text.StringBuilder _text = new();
    private int _next;

    /// <summary>The plan once its last line is here.</summary>
    public SessionPlan? Add(IReadOnlyList<string> fields)
    {
        int part = SessionProtocol.Int(fields, 1, -1), parts = SessionProtocol.Int(fields, 2);
        if (part == 0)
        {
            _text.Clear();
            _next = 0;
        }

        string text = SessionProtocol.Text(fields, 3);
        if (part < 0 || part != _next || part >= parts || _text.Length + text.Length > SessionPlan.MaxTextLength)
        {
            _next = -1;
            return null;
        }

        _text.Append(text);
        _next++;
        return _next == parts ? SessionPlan.Parse(_text.ToString()) : null;
    }
}
