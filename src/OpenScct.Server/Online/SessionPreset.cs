using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenScct.Core;

namespace OpenScct.Server.Online;

/// <summary>
/// A named setup of Create a session (docs/MENUS.md, "Session presets"): map and mode, rules, alternate rules, bots and
/// playlist. It has no place for the password, the port, the server's name or anything about the player. Everything in it
/// is checked and in range. A preset without a map (<see cref="HasMap"/>) is for any map and mode.
/// </summary>
public sealed record SessionPreset
{
    public const int MaxTitleLength = 32;

    /// <summary>The longest text of one preset: a full playlist and a full lineup need far less.</summary>
    public const int MaxTextLength = 48 * 1024;

    private static readonly HashSet<string> s_settings = [.. Keys(new LobbySetup().ToOptions()), "SvmHack", "SvmKo", "SvmCloak", "SvmGunsOff"];

    public SessionPreset(string? title, LobbySetup setup, SessionPlan plan, BotLineup bots, bool playersChosen = true)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(bots);
        Title = CleanTitle(title) is { Length: > 0 } clean ? clean : "Session preset";
        string map = PlaylistEntry.IsMapName(setup.Map) ? setup.Map : string.Empty;
        // Through the options, so a preset is the same before and after it is saved.
        setup = LobbySetup.FromOptions((setup with
        {
            Map = map, Mode = PlaylistEntry.IsMode(setup.Mode) ? setup.Mode : EGameMode.GM_Multi, DisksMax = Math.Clamp(setup.DisksMax, 0, byte.MaxValue),
            Disks = Math.Clamp(setup.Disks, 0, byte.MaxValue), DisksToWin = Math.Clamp(setup.DisksToWin, 0, byte.MaxValue),
            RandomMap = setup.RandomMap && !plan.Playlist.On, MaxPlayers = Math.Max(setup.MaxPlayers, LobbySetup.MinMaxPlayers),
        }).ToOptions(), new LobbySetup { Map = map });
        (Setup, Plan, Bots, PlayersChosen) = (setup, plan, bots, playersChosen);
    }

    public string Title { get; }

    public LobbySetup Setup { get; }

    public SessionPlan Plan { get; }

    public BotLineup Bots { get; }

    /// <summary>Whether the player slots are the host's choice. Otherwise they follow the map.</summary>
    public bool PlayersChosen { get; }

    public bool HasMap => Setup.Map.Length > 0;

    public SessionPreset Titled(string? title) => new(title, Setup, Plan, Bots, PlayersChosen);

    public static string CleanTitle(string? title) => BotProfile.CleanName(title, MaxTitleLength);

    /// <summary>One line for each part, <c>title</c> first.</summary>
    public string ToText() => string.Join('\n',
        "title " + Uri.EscapeDataString(Title), "setup " + Setup.ToOptions(), "plan " + Plan.ToText(), "bots " + Bots.ToText(), "slots " + (PlayersChosen ? "1" : "0"));

    /// <summary>
    /// Reads one preset, or null for a text without a title or a setup. <paramref name="notes"/> gets what this version left
    /// out or changed, in words. The text itself is never shown.
    /// </summary>
    public static SessionPreset? Parse(string? text, ICollection<string>? notes = null)
    {
        if (text is null || text.Length > MaxTextLength) return null;
        string? title = null, options = null;
        SessionPlan? plan = null;
        BotLineup bots = BotLineup.Empty;
        bool chosen = true, newer = false, bounded = false, fewerBots = false, fewerMaps = false;
        foreach (string line in text.Split('\n'))
        {
            int space = line.IndexOf(' ', StringComparison.Ordinal);
            string value = space < 0 ? string.Empty : line[(space + 1)..];
            switch (space < 0 ? line : line[..space])
            {
                case "title":
                    title = Uri.UnescapeDataString(value);
                    break;
                case "setup":
                    options = value;
                    break;
                case "plan":
                    plan = SessionPlan.Parse(value);
                    fewerMaps = plan is null || plan.Playlist.Entries.Count < value.Count(c => c == ';');
                    break;
                case "bots":
                    bots = BotLineup.FromText(value);
                    fewerBots = bots.ToText() != value;
                    break;
                case "slots":
                    chosen = value != "0";
                    break;
                case "":
                    break;
                default:
                    newer = true;
                    break;
            }
        }

        if (title is null || options is null || !options.StartsWith('?')) return null;
        var preset = new SessionPreset(title, LobbySetup.FromOptions(options, new LobbySetup { Map = string.Empty }), plan ?? SessionPlan.Default, bots, chosen);
        newer |= Keys(options).Any(k => !s_settings.Contains(k));
        bounded = !newer && preset.Setup.ToOptions() != options;
        if (newer) notes?.Add($"{preset.Title}: it has settings this version does not know. They are left out.");
        if (bounded) notes?.Add($"{preset.Title}: some settings were outside what the game allows. The nearest ones are used.");
        if (fewerMaps) notes?.Add($"{preset.Title}: part of its playlist could not be read.");
        if (fewerBots) notes?.Add($"{preset.Title}: some settings of its bots could not be used.");
        return preset;
    }

    private static IEnumerable<string> Keys(string options) =>
        options.Split('?', StringSplitOptions.RemoveEmptyEntries).Select(o => o.Split('=', 2)[0]);
}

/// <summary>What adding imported presets did: the titles added, how many had to be renamed, were there already or did not fit.</summary>
public sealed record PresetImport(SessionPresetLibrary Library, IReadOnlyList<string> Added, int Renamed, int Known, int NoRoom);

/// <summary>The player's session presets in the order they were made. No two share a title, whatever its case. Immutable.</summary>
public sealed class SessionPresetLibrary : IEquatable<SessionPresetLibrary>
{
    public const int MaxPresets = 100;

    private readonly SessionPreset[] _presets;

    private SessionPresetLibrary(IEnumerable<SessionPreset> presets) => _presets = [.. presets];

    public static SessionPresetLibrary Empty { get; } = new([]);

    /// <summary>What a player without presets starts from. They are plain setups for any map, free to change or delete.</summary>
    public static SessionPresetLibrary Examples { get; } = From(
    [
        new("Standard", AnyMap, SessionPlan.Default, BotLineup.Empty, playersChosen: false),
        new("Practice", AnyMap with { TimeLimit = 0, SpyLives = 0, MercLives = 0, RespawnSeconds = LobbySetup.MinRespawn, Practice = true },
            SessionPlan.Default, BotLineup.Empty, playersChosen: false),
        new("Few gadgets", AnyMap with { Alternate = AlternateRules.Default with { On = true, SpyGadgetCount = 2, MercGadgetCount = 2 } },
            SessionPlan.Default, BotLineup.Empty, playersChosen: false),
    ]);

    /// <summary>What most maps set for Story.</summary>
    private static LobbySetup AnyMap => new() { Map = string.Empty, TimeLimit = 10, SpyLives = 4, MercLives = 3, RespawnSeconds = 10 };

    public IReadOnlyList<SessionPreset> Presets => _presets;

    public bool IsFull => _presets.Length >= MaxPresets;

    public static SessionPresetLibrary From(IEnumerable<SessionPreset> presets)
    {
        ArgumentNullException.ThrowIfNull(presets);
        SessionPresetLibrary library = Empty;
        foreach (SessionPreset preset in presets) library = library.Add(preset, out _);
        return library;
    }

    public SessionPreset? Find(string? title) => Array.Find(_presets, p => Same(p.Title, title));

    /// <summary>Adds a preset under its title, or that title with a number when it is taken. Nothing changes when the library is full.</summary>
    public SessionPresetLibrary Add(SessionPreset preset, out string title)
    {
        ArgumentNullException.ThrowIfNull(preset);
        title = FreeTitle(preset.Title);
        return IsFull ? this : new(_presets.Append(preset.Titled(title)));
    }

    /// <summary>Puts <paramref name="preset"/> in the place of the one called <paramref name="title"/>. Nothing changes when its new title is another one's.</summary>
    public SessionPresetLibrary Replace(string title, SessionPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        return Find(title) is not { } old || (Find(preset.Title) is { } holder && !ReferenceEquals(holder, old)) ? this
            : new(_presets.Select(p => ReferenceEquals(p, old) ? preset : p));
    }

    public SessionPresetLibrary Remove(string title) => new(_presets.Where(p => !Same(p.Title, title)));

    /// <summary>
    /// Adds shared presets. One with the title and the settings of one already here is left out. One that only shares the
    /// title gets a new title, so an import never changes a preset the player has.
    /// </summary>
    public PresetImport Import(IEnumerable<SessionPreset> presets)
    {
        ArgumentNullException.ThrowIfNull(presets);
        SessionPresetLibrary library = this;
        var added = new List<string>();
        int renamed = 0, known = 0, noRoom = 0;
        foreach (SessionPreset preset in presets)
        {
            if (library.Find(preset.Title) is { } same && same.Titled(preset.Title) == preset)
            {
                known++;
            }
            else if (library.IsFull)
            {
                noRoom++;
            }
            else
            {
                library = library.Add(preset, out string title);
                added.Add(title);
                if (title != preset.Title) renamed++;
            }
        }

        return new(library, added, renamed, known, noRoom);
    }

    private string FreeTitle(string title)
    {
        string free = title;
        for (int n = 2; Find(free) is not null; n++)
        {
            string suffix = " " + n.ToString(CultureInfo.InvariantCulture);
            free = title[..Math.Min(title.Length, SessionPreset.MaxTitleLength - suffix.Length)].TrimEnd() + suffix;
        }

        return free;
    }

    public bool Equals(SessionPresetLibrary? other) => other is not null && _presets.SequenceEqual(other._presets);

    public override bool Equals(object? obj) => Equals(obj as SessionPresetLibrary);

    public override int GetHashCode() => _presets.Length;

    private static bool Same(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
