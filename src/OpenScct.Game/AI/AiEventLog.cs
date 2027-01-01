using System;
using System.Collections.Generic;

namespace OpenScct.Game.AI;

/// <summary>A ring of the bot's recent decisions and failures. Never log ticks: each entry costs a string.</summary>
public sealed class AiEventLog
{
    public const int Capacity = 64;

    private readonly (float Time, string Text)[] _entries = new (float, string)[Capacity];

    /// <summary>Entries written so far. The newest is number Total - 1.</summary>
    public int Total { get; private set; }

    public void Add(float now, string text)
    {
        _entries[Total % Capacity] = (now, text ?? throw new ArgumentNullException(nameof(text)));
        Total++;
    }

    /// <summary>The entries from number <paramref name="from"/> on that are still held, oldest first.</summary>
    public IEnumerable<(float Time, string Text)> Since(int from)
    {
        for (int i = Math.Max(from, Total - Capacity); i < Total; i++)
        {
            yield return _entries[i % Capacity];
        }
    }
}