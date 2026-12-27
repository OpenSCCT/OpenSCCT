using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenScct.Net.Discovery;

namespace OpenScctGame.UI;

/// <summary>A side's players and places in a listed session.</summary>
public readonly record struct SessionSide(int Players, int Places)
{
    public int Open => Math.Max(0, Places - Players);
}

/// <summary>
/// What the main menu says about the listed sessions: which ones wait for players, which one Quick join takes and what
/// it still needs. No Godot dependency.
/// </summary>
public static class MenuSessions
{
    /// <summary>A ping from here on counts as far away: a nearer session goes first.</summary>
    public const int FarPingMs = 150;

    private const byte Spies = 0, Mercs = 1;

    /// <summary>
    /// The sessions with somebody in them and a free place that this player can join without a password, best first:
    /// near before far, a lobby before a round in progress, then the fewest places left to fill.
    /// </summary>
    public static IReadOnlyList<ServerEntry> Waiting(ServerListResponse? list, Func<ServerEntry, string?> problem, Func<ServerEntry, int> pingMs)
    {
        ArgumentNullException.ThrowIfNull(problem);
        ArgumentNullException.ThrowIfNull(pingMs);
        return Open(list, problem).Where(s => s.Players > 0)
            .OrderBy(s => pingMs(s) >= FarPingMs)
            .ThenBy(s => s.Phase is SessionPhase.Lobby ? 0 : 1)
            .ThenBy(s => s.MaxPlayers - s.Players)
            .ThenBy(s => s.Id, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Every listed game this player can join without a password, empty ones included.</summary>
    public static IEnumerable<ServerEntry> Open(ServerListResponse? list, Func<ServerEntry, string?> problem) =>
        list?.Servers.Where(s => s.Kind == ServerKind.Game && !s.Password && !s.Practice && s.MaxPlayers > s.Players &&
            problem(s) is null) ?? [];

    /// <summary>
    /// The players and places of the spies and the mercenaries, or null when the list does not say every player's side
    /// or a side holds more than half the session.
    /// </summary>
    public static (SessionSide Spies, SessionSide Mercs)? Sides(ServerEntry session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return Sides(session.Players, session.MaxPlayers, session.PlayerTeams);
    }

    /// <summary>The same from the counts and every listed player's side. Bots have a side but no count, so they give null.</summary>
    public static (SessionSide Spies, SessionSide Mercs)? Sides(int players, int maxPlayers, IEnumerable<byte> teams)
    {
        ArgumentNullException.ThrowIfNull(teams);
        if (maxPlayers < 2 || maxPlayers % 2 != 0) return null;
        int spies = 0, mercs = 0, half = maxPlayers / 2;
        foreach (byte team in teams)
        {
            if (team == Spies) spies++;
            else if (team == Mercs) mercs++;
        }

        return spies + mercs != players || spies > half || mercs > half
            ? null : (new SessionSide(spies, half), new SessionSide(mercs, half));
    }

    /// <summary>What a session still needs: "needs one mercenary", "needs 2 spies", "has 3 places free".</summary>
    public static string Needs(ServerEntry session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (Sides(session) is { } sides)
        {
            if (sides.Spies.Open == 0) return "needs " + Count(sides.Mercs.Open, "mercenary", "mercenaries");
            if (sides.Mercs.Open == 0) return "needs " + Count(sides.Spies.Open, "spy", "spies");
        }

        return "has " + Count(Math.Max(0, session.MaxPlayers - session.Players), "place", "places") + " free";
    }

    /// <summary>
    /// A map name for running text: the original's list writes every name in capitals ("STEEL SQUAT"), which reads as
    /// shouting in a sentence. A name with any small letter stays as its author wrote it, and so do Roman numerals.
    /// </summary>
    public static string Spoken(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Any(char.IsLower) || !name.Any(char.IsLetter)) return name;
        return string.Join(' ', name.Split(' ').Select(word => word.Length > 0 && word.All(c => c is 'I' or 'V' or 'X')
            ? word : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(word.ToLowerInvariant())));
    }

    /// <summary>"one spy", "2 spies".</summary>
    public static string Count(long count, string one, string many) =>
        count == 1 ? "one " + one : string.Create(CultureInfo.InvariantCulture, $"{count:N0} {many}");
}
