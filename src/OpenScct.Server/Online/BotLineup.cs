using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenScct.Server.Online;

/// <summary>
/// The host's customized bots (docs/ONLINE.md, "Customized bots"). Kept apart from <see cref="LobbySetup"/>: they
/// outlive every change of map, mode and rules, and the setup's line has no room for them. Immutable. Only bots that
/// differ from the default are held.
/// </summary>
public sealed class BotLineup : IEquatable<BotLineup>
{
    private readonly SortedDictionary<(byte Team, int Number), BotProfile> _bots;

    private BotLineup(IEnumerable<BotProfile> bots)
    {
        _bots = new();
        foreach (BotProfile bot in bots)
        {
            if (BotProfile.IsSlot(bot.Team, bot.Number) && bot.Checked() is { IsDefault: false } safe)
            {
                _bots[(safe.Team, safe.Number)] = safe;
            }
        }
    }

    public static BotLineup Empty { get; } = new([]);

    public IReadOnlyCollection<BotProfile> Customized => _bots.Values;

    /// <summary>The bot with this number on its side, default when the host never touched it.</summary>
    public BotProfile this[byte team, int number] =>
        _bots.TryGetValue((team, number), out BotProfile? bot) ? bot : new BotProfile(team, number);

    public BotLineup With(BotProfile bot)
    {
        ArgumentNullException.ThrowIfNull(bot);
        return new(_bots.Values.Where(b => (b.Team, b.Number) != (bot.Team, bot.Number)).Append(bot));
    }

    /// <summary>The bots that differ from <paramref name="before"/>, those put back to the default included.</summary>
    public IEnumerable<BotProfile> ChangesFrom(BotLineup before)
    {
        ArgumentNullException.ThrowIfNull(before);
        return _bots.Keys.Union(before._bots.Keys).Select(k => this[k.Team, k.Number]).Where(b => b != before[b.Team, b.Number]);
    }

    /// <summary>The whole lineup for the settings file.</summary>
    public string ToText() => string.Join(';', _bots.Values.Select(b => b.ToText()));

    public static BotLineup FromText(string? text) =>
        new((text ?? string.Empty).Split(';').Select(BotProfile.Parse).OfType<BotProfile>());

    public bool Equals(BotLineup? other) => other is not null && _bots.Values.SequenceEqual(other._bots.Values);

    public override bool Equals(object? obj) => Equals(obj as BotLineup);

    public override int GetHashCode() => _bots.Count;
}
