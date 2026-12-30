using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Server;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>A host's map playlist while it is edited (docs/MENUS.md, "Map playlist"), without Godot so it is tested alone.</summary>
public sealed class PlaylistEditModel(HostPlaylist start, Func<string, bool> installed, Func<string, IReadOnlyList<EGameMode>> modes)
{
    private readonly HostPlaylist _start = start;

    public HostPlaylist Playlist { get; private set; } = start;

    /// <summary>The chosen entry, or -1 in an empty list.</summary>
    public int Selected { get; private set; } = start.Entries.Count > 0 ? 0 : -1;

    public PlaylistEntry? Entry => Selected >= 0 ? Playlist.Entries[Selected] : null;

    public bool IsChanged => !Playlist.Equals(_start);

    public event Action? Changed;

    public bool IsInstalled(PlaylistEntry entry) => installed(entry.Map);

    /// <summary>What an entry can be played in. A map this PC does not have keeps the mode it came with.</summary>
    public IReadOnlyList<EGameMode> Modes(PlaylistEntry entry) => installed(entry.Map) ? modes(entry.Map) : [entry.Mode];

    public void Select(int at) => Set(Playlist, at);

    /// <summary>Adds a map at the end, in <paramref name="wanted"/> or its first mode when it lacks that. The first map switches the playlist on.</summary>
    public bool Add(string map, EGameMode wanted) => Add([(map, wanted)]) > 0;

    /// <summary>Adds a ready-made playlist's maps. Returns how many: the list may be full.</summary>
    public int Add(MapPlaylist list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return Add(list.Maps.Select(m => (m, list.Mode)));
    }

    private int Add(IEnumerable<(string Map, EGameMode Mode)> maps)
    {
        int before = Playlist.Entries.Count;
        HostPlaylist longer = Playlist.With(Playlist.Entries.Concat(maps.Select(m =>
            new PlaylistEntry(m.Map, installed(m.Map) && modes(m.Map) is { Count: > 0 } has && !has.Contains(m.Mode) ? has[0] : m.Mode))));
        int added = longer.Entries.Count - before;
        if (added > 0) Set(before == 0 ? longer.Turned(true) : longer, longer.Entries.Count - 1);
        return added;
    }

    public void Remove()
    {
        if (Entry is null) return;
        PlaylistEntry[] left = [.. Playlist.Entries.Where((_, i) => i != Selected)];
        Set(Playlist.With(left), Selected);
    }

    public void Clear() => Set(Playlist.With([]), -1);

    public bool CanMove(int by) => Entry is not null && Selected + by >= 0 && Selected + by < Playlist.Entries.Count;

    public void Move(int by)
    {
        if (!CanMove(by)) return;
        var entries = Playlist.Entries.ToList();
        (entries[Selected], entries[Selected + by]) = (entries[Selected + by], entries[Selected]);
        Set(Playlist.With(entries), Selected + by);
    }

    public void SetMode(EGameMode mode)
    {
        if (Entry is not { } entry || !Modes(entry).Contains(mode)) return;
        Set(Playlist.With(Playlist.Entries.Select((e, i) => i == Selected ? e with { Mode = mode } : e)), Selected);
    }

    public void Shuffle(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        PlaylistEntry[] entries = [.. Playlist.Entries];
        random.Shuffle(entries);
        Set(Playlist.With(entries), Selected);
    }

    public void SetOn(bool on) => Set(Playlist.Turned(on), Selected);

    public void SetRepeat(bool repeat) => Set(Playlist.Repeating(repeat), Selected);

    private void Set(HostPlaylist next, int selected)
    {
        Playlist = next;
        Selected = Math.Clamp(selected, next.Entries.Count > 0 ? 0 : -1, next.Entries.Count - 1);
        Changed?.Invoke();
    }
}
