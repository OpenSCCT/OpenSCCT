using System;
using System.Collections.Generic;

namespace OpenScct.Game.AI;

public sealed partial class AiWorld
{
    private readonly Dictionary<int, NavCrawlWay> _crawls = new();

    /// <summary>Ways through crawlspaces in the spies' graph, by link.</summary>
    public IReadOnlyDictionary<int, NavCrawlWay> Crawls => _crawls;

    /// <summary>Installs the crawls that <see cref="NavCrawls.Add"/> added to the spies' graph.</summary>
    public void SetCrawls(IReadOnlyList<NavCrawlWay> ways)
    {
        ArgumentNullException.ThrowIfNull(ways);
        _crawls.Clear();
        foreach (NavCrawlWay way in ways) _crawls[way.Link] = way;
    }
}
