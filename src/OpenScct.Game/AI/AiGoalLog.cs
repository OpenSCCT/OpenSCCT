using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OpenScct.Game.AI;

/// <summary>How a goal ended.</summary>
public enum AiGoalEnd : byte
{
    /// <summary>It did what it was for.</summary>
    Done,

    /// <summary>It could not be done: no way there, no answer, given up.</summary>
    Failed,

    /// <summary>Something else came first.</summary>
    Left,

    /// <summary>The bot went down on it.</summary>
    Died,
}

/// <summary>One way a goal ended: how, how far it had come and why.</summary>
public readonly record struct AiGoalEnding(int Goal, AiGoalEnd End, string Stage, string Reason);

/// <summary>
/// How a bot's goals ended over a match, counted by goal, stage and reason, for finding out what stops the bots on a
/// map. Diagnostics only: nothing a bot decides reads it (docs/AI.md, "Goal endings").
/// </summary>
public sealed class AiGoalLog
{
    private readonly Dictionary<AiGoalEnding, (int Times, float Seconds)> _endings = new();

    /// <summary>The endings, the most frequent first.</summary>
    public IEnumerable<(AiGoalEnding Ending, int Times, float Seconds)> Endings => _endings
        .Select(e => (e.Key, e.Value.Times, e.Value.Seconds))
        .OrderByDescending(e => e.Times).ThenBy(e => e.Key.Goal).ThenBy(e => e.Key.End)
        .ThenBy(e => e.Key.Stage, StringComparer.Ordinal).ThenBy(e => e.Key.Reason, StringComparer.Ordinal);

    public int Count(int goal, AiGoalEnd end) => _endings.Where(e => e.Key.Goal == goal && e.Key.End == end).Sum(e => e.Value.Times);

    internal void Add(AiGoalEnding ending, float seconds)
    {
        (int times, float total) = _endings.GetValueOrDefault(ending);
        _endings[ending] = (times + 1, total + MathF.Max(0f, seconds));
    }

    /// <summary>One line: "hack left on the way: seen x4 31s; ...".</summary>
    public string Text(Func<int, string> goalName)
    {
        ArgumentNullException.ThrowIfNull(goalName);
        return string.Join("; ", Endings.Select(e => string.Create(CultureInfo.InvariantCulture,
            $"{goalName(e.Ending.Goal)} {Describe(e.Ending)} x{e.Times} {e.Seconds:F0}s")));
    }

    internal static string Describe(AiGoalEnding e) =>
        e.End.ToString().ToLowerInvariant() + (e.Stage.Length > 0 ? " " + e.Stage : "") + (e.Reason.Length > 0 ? ": " + e.Reason : "");
}
