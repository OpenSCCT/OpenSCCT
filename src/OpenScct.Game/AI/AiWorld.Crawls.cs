using System;
using System.Collections.Generic;

namespace OpenScct.Game.AI;

public sealed partial class AiWorld
{
    private readonly Dictionary<int, NavCrawlWay> _crawls = new();

    /// <summary>The ways through crawlspaces in the spies' graph, by link.</summary>
    public IReadOnlyDictionary<int, NavCrawlWay> Crawls => _crawls;

    /// <summary>Takes the crawls added to the spies' graph (<see cref="NavCrawls.Add"/>).</summary>
    public void SetCrawls(IReadOnlyList<NavCrawlWay> ways)
    {
        ArgumentNullException.ThrowIfNull(ways);
        _crawls.Clear();
        foreach (NavCrawlWay way in ways) _crawls[way.Link] = way;
    }
}
