using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Net.Discovery;

namespace OpenScctGame.UI;

/// <summary>Why this install cannot enter a session.</summary>
public enum JoinBlock { None, OtherBuild, MissingMap, OtherMapVersion, SignIn, Full }

/// <summary>Where a session was found.</summary>
public enum SessionSource { Internet, Local, Saved }

/// <summary>What the Play page's large button does with the selected session.</summary>
public enum SessionAction
{
    /// <summary>Nothing helps: another build of the game.</summary>
    None,

    /// <summary>Join, on the side the server picks.</summary>
    Join,
    JoinSpies,
    JoinMercs,

    /// <summary>Only a spectator's place is left.</summary>
    Watch,
    SignIn,
    GetMaps,
}

/// <summary>One session as the Play page lists it.</summary>
public sealed record SessionItem
{
    public required string Key { get; init; }

    public SessionSource Source { get; init; }

    /// <summary>The id on the session server, or empty: the same session can also answer on the local network.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>"ip:port" when the session answers directly, else empty.</summary>
    public string Address { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Map { get; init; } = string.Empty;

    public int Mode { get; init; }

    public SessionPhase Phase { get; init; }

    public int Players { get; init; }

    public int MaxPlayers { get; init; }

    public int PingMs { get; init; } = -1;

    public bool Password { get; init; }

    public bool Dedicated { get; init; }

    public bool Practice { get; init; }

    public JoinBlock Block { get; init; }

    public IReadOnlyList<ServerInfoPlayer> People { get; init; } = [];

    /// <summary>The places of both sides, or null when they are not known (<see cref="MenuSessions.Sides(int,int,IEnumerable{byte})"/>).</summary>
    public (SessionSide Spies, SessionSide Mercs)? Sides => MenuSessions.Sides(Players, MaxPlayers, People.Select(p => p.Team));
}

/// <summary>What the Play page's filters ask for. Everything off shows every session.</summary>
public readonly record struct SessionFilter(SessionSource? Source = null, bool SpyPlace = false, bool MercPlace = false, bool HideFull = false,
    bool NoPassword = false)
{
    public bool Any => Source is not null || SpyPlace || MercPlace || HideFull || NoPassword;
}

/// <summary>The Play page's list: which sessions are shown, in which order, and what can be done with one. No Godot dependency.</summary>
public static class SessionBoard
{
    /// <summary>
    /// The sessions of <paramref name="filter"/>, one line for each: those this player can enter first, then those with
    /// somebody in, near before far, a lobby before a round, the fullest, and the name.
    /// </summary>
    public static IReadOnlyList<SessionItem> Shown(IEnumerable<SessionItem> sessions, SessionFilter filter)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        return Once(sessions.Where(s => Matches(s, filter)))
            .OrderBy(s => s.Block switch { JoinBlock.None => 0, JoinBlock.Full => 1, _ => 2 })
            .ThenBy(s => s.Players == 0)
            .ThenBy(s => s.PingMs >= MenuSessions.FarPingMs)
            .ThenBy(s => s.Phase is SessionPhase.Lobby ? 0 : 1)
            .ThenByDescending(s => s.Players)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Key, StringComparer.Ordinal).ToArray();
    }

    private static bool Matches(SessionItem session, SessionFilter filter) =>
        (filter.Source is not { } source || session.Source == source) &&
        (!filter.SpyPlace || session.Sides is { Spies.Open: > 0 }) &&
        (!filter.MercPlace || session.Sides is { Mercs.Open: > 0 }) &&
        (!filter.HideFull || session.Block != JoinBlock.Full) &&
        (!filter.NoPassword || !session.Password);

    /// <summary>
    /// A session can be listed online, answer on the local network and be saved. It is shown once, by the way that reaches
    /// it most directly.
    /// </summary>
    private static List<SessionItem> Once(IEnumerable<SessionItem> sessions)
    {
        var kept = new List<SessionItem>();
        foreach (SessionItem session in sessions.OrderBy(s => s.Source switch { SessionSource.Local => 0, SessionSource.Saved => 1, _ => 2 }))
            if (!kept.Exists(k => Same(k, session))) kept.Add(session);
        return kept;
    }

    public static bool Same(SessionItem a, SessionItem b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Key == b.Key || (a.Id.Length > 0 && a.Id == b.Id) || (a.Address.Length > 0 && a.Address == b.Address);
    }

    /// <summary>
    /// The large button. It names a side only while that side has the last places in a lobby: with both open the server
    /// picks, and a round in progress is watched until the next one.
    /// </summary>
    public static SessionAction Action(SessionItem session)
    {
        ArgumentNullException.ThrowIfNull(session);
        switch (session.Block)
        {
            case JoinBlock.OtherBuild: return SessionAction.None;
            case JoinBlock.MissingMap or JoinBlock.OtherMapVersion: return SessionAction.GetMaps;
            case JoinBlock.SignIn: return SessionAction.SignIn;
            case JoinBlock.Full: return SessionAction.Watch;
        }

        if (session.Phase is not SessionPhase.Lobby || session.Sides is not { } sides) return SessionAction.Join;
        return sides.Spies.Open == 0 ? SessionAction.JoinMercs : sides.Mercs.Open == 0 ? SessionAction.JoinSpies : SessionAction.Join;
    }
}
