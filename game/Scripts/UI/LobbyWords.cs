using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenScct.Core;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>Where the lobby stands, as the line beside Ready tells it.</summary>
public sealed record LobbyStanding
{
    /// <summary>The local player is in the lobby.</summary>
    public bool Present { get; init; } = true;

    public bool Watching { get; init; }

    public bool Ready { get; init; }

    /// <summary>The local player's button starts the match.</summary>
    public bool CanLaunch { get; init; }

    public bool PreparingBots { get; init; }

    public bool Launching { get; init; }

    public int Seconds { get; init; }

    /// <summary>Somebody, a bot too, is on a side.</summary>
    public bool AnyoneOnASide { get; init; } = true;

    /// <summary>Everybody else who is on a side and not ready.</summary>
    public IReadOnlyList<string> Waiting { get; init; } = [];

    /// <summary>Others who cannot play the map: the name, and whether they have another version of it.</summary>
    public IReadOnlyList<(string Name, bool OtherVersion)> MapProblems { get; init; } = [];

    /// <summary>What is said about this player's own missing map.</summary>
    public string? Download { get; init; }
}

/// <summary>
/// The words of the "In the light" Lobby Room, without Godot so they are tested alone. The server decides who may start
/// and when.
/// </summary>
public static class LobbyWords
{
    private const int NamesInFull = 3;

    /// <summary>The match in one line, under the map's name.</summary>
    /// <param name="host">The host's name, or null for a dedicated server.</param>
    public static string Match(LobbySetup s, string server, string? host, bool local)
    {
        ArgumentNullException.ThrowIfNull(s);
        string time = s.TimeLimit switch { 0 => "no time limit", 1 => "1 minute", _ => string.Create(CultureInfo.InvariantCulture, $"{s.TimeLimit} minutes") };
        string by = local ? "hosted by you" : host is null ? "on a dedicated server" : "hosted by " + host;
        string where = server.Length > 0 ? server + ", " + by : char.ToUpperInvariant(by[0]) + by[1..];
        return string.Create(CultureInfo.InvariantCulture, $"{LobbySetup.ModeName(s.Mode)}, {time}, up to {s.MaxPlayers} players. {where}.");
    }

    /// <summary>Who is on a side.</summary>
    public static string Count(int people, int bots)
    {
        string players = People(people, "player"), machines = People(bots, "bot");
        return people == 0 ? bots == 0 ? string.Empty : machines : bots == 0 ? players : players + ", " + machines;

        static string People(int n, string what) => string.Create(CultureInfo.InvariantCulture, $"{n} {what}{(n == 1 ? "" : "s")}");
    }

    /// <summary>What an empty side says.</summary>
    public static string Nobody(LobbySetup s, bool spies)
    {
        ArgumentNullException.ThrowIfNull(s);
        return spies && s.Mode == EGameMode.GM_MercDeathMatch ? "Everyone plays a mercenary in this mode." : "Nobody yet.";
    }

    /// <summary>"Ada", "Ada and Ben", "Ada, Ben and 3 others".</summary>
    public static string Names(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count == 0) return string.Empty;
        if (names.Count == 1) return names[0];
        int shown = names.Count <= NamesInFull ? names.Count - 1 : NamesInFull - 1;
        string last = names.Count <= NamesInFull ? names[^1] : string.Create(CultureInfo.InvariantCulture, $"{names.Count - shown} others");
        return string.Join(", ", names.Take(shown)) + " and " + last;
    }

    /// <summary>What the lobby waits for.</summary>
    public static string Status(LobbyStanding at)
    {
        ArgumentNullException.ThrowIfNull(at);
        if (at.PreparingBots) return "Getting the bots ready for this map.";
        if (at.Launching) return at.Seconds == 1 ? "The match starts in 1 second." : string.Create(CultureInfo.InvariantCulture, $"The match starts in {Math.Max(0, at.Seconds)} seconds.");
        if (!at.Present) return "Joining the lobby.";
        if (!string.IsNullOrEmpty(at.Download)) return at.Download;
        if (!at.AnyoneOnASide) return "Nobody has joined a side yet.";
        if (at.Watching && !at.CanLaunch) return "You are watching. Join a side to play.";
        if (at.MapProblems.Count > 0)
        {
            string[] without = [.. at.MapProblems.Where(p => !p.OtherVersion).Select(p => p.Name)], other = [.. at.MapProblems.Where(p => p.OtherVersion).Select(p => p.Name)];
            string missing = without.Length == 0 ? string.Empty : Names(without) + (without.Length == 1 ? " does not have this map." : " do not have this map.");
            string differs = other.Length == 0 ? string.Empty : Names(other) + (other.Length == 1 ? " has" : " have") + " another version of this map.";
            return (missing + " " + differs).Trim();
        }

        bool you = !at.Watching && !at.Ready;
        if (you && at.Waiting.Count == 0) return at.CanLaunch ? "Everyone else is ready. Press Ready, then start." : "Waiting for you. Press Ready when your loadout is set.";
        if (you || at.Waiting.Count > 0)
            return "Waiting for " + Names(you ? ["you", .. at.Waiting] : at.Waiting) + (at.CanLaunch ? ". You can start when everyone is ready." : ".");
        return at.CanLaunch ? "Everyone is ready. Start when you like." : "Everyone is ready. The host starts the match.";
    }

    /// <summary>The large button. The host is never asked to be ready.</summary>
    public static string MainAction(bool host, bool ready, bool launching) =>
        host ? launching ? "Cancel start" : "Start match" : ready ? "Cancel ready" : "Ready";

    /// <summary>The voice volumes a step goes through, in percent.</summary>
    private static readonly int[] Volumes = [0, 25, 50, 75, 100, 150, 200];

    /// <summary>The next voice volume up or down from the one in use, 0 to 2.</summary>
    public static float StepVolume(float volume, int by)
    {
        int now = (int)MathF.Round(volume * 100f);
        int next = by > 0 ? Volumes.FirstOrDefault(v => v > now, Volumes[^1]) : Volumes.LastOrDefault(v => v < now, Volumes[0]);
        return next / 100f;
    }
}
