using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

public sealed partial class AiWorld
{
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: ways in closer together than this count as one (uu)")]
    private const float WaysInApart = 220f;

    private List<FVector>? _waysIn;

    /// <summary>Merc floors where spies arrive from places mercs cannot walk to. Found once a match.</summary>
    public IReadOnlyList<FVector> WaysIn => _waysIn ??= FindWaysIn();

    private List<FVector> FindWaysIn()
    {
        var found = new List<FVector>();
        var links = SpyNav.Links;
        ChargeWork(links.Count * 2);
        foreach (NavLink link in links)
        {
            bool climb = link.Kind is NavEdgeKind.LadderUp or NavEdgeKind.LadderDown or NavEdgeKind.PipeClimb or NavEdgeKind.ZipLine or
                NavEdgeKind.HandOverHand or NavEdgeKind.PipeToBar or NavEdgeKind.BarToZip or NavEdgeKind.PipeToBarToZip or NavEdgeKind.Crawl;
            if (!climb && !(link.From >= 0 && link.From < SpyNav.NodeCount && BeyondMercs(link.From))) continue;
            int node = MercNav.NearestNode(link.End, 0f, 140f);
            if (node < 0 || !MercNav.Node(node).Standing) continue;
            FVector floor = MercNav.Node(node).Floor;
            bool known = false;
            foreach (FVector other in found) known |= (other - floor).SizeSquared() < WaysInApart * WaysInApart;
            if (!known) found.Add(floor);
        }

        return found;
    }

    /// <summary>True when a way in is within <paramref name="range"/> of <paramref name="at"/>.</summary>
    public bool WayInNear(FVector at, float range)
    {
        foreach (FVector way in WaysIn)
        {
            if ((way - at).SizeSquared() < range * range) return true;
        }

        return false;
    }
}
