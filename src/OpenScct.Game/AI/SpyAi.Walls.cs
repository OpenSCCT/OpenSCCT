using System.Collections.Generic;
using System.Runtime.CompilerServices;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>
/// Walls that a switch brings down in front of an objective (Factory's digger, which breaks through to the Transformer
/// Room): somebody who knows the map presses the switch (docs/AI.md, "Errands").
/// </summary>
public sealed partial class SpyAi
{
    private float _wallLookAt = -100f;

    /// <summary>The wall the errand under way is to bring down, or null.</summary>
    private NavOpening? _wall;

    /// <summary>Sets out to the switch of a wall that shuts an open terminal off. 0 with none, or while the walks are being measured.</summary>
    private float LookForWall(float now)
    {
        if (now < _wallLookAt) return 0f;
        IReadOnlyList<NavOpening> ways = World.ClosedWays(Spy);
        bool any = false;
        foreach (NavOpening way in ways) any |= way is { ByEvent: true, Closed: true };
        if (!any)
        {
            _wallLookAt = now + SpyAiK.WallLookSeconds;
            return 0f;
        }

        if (WholeGraphCosts() is not { } costs) return 0f;
        _wallLookAt = now + SpyAiK.WallLookSeconds;
        // With another objective to be had only a switch near the way is worth it.
        float reach = _terminalFound ? AiErrandK.SpyDeviceCost : float.MaxValue;
        foreach (SInterrupteur button in World.Devices.Switches)
        {
            if (!AiDevices.Pressable(button, Pc, now) || button.TriggerInteraction is not { } entry || !ErrandOpen(entry, now)) continue;
            foreach (NavOpening way in ways)
            {
                if (way is not { ByEvent: true, Closed: true } || !World.DoorEvents.Reaches(button.Event, way.Boards[0].Tag) ||
                    !OpensATerminal(way.Boards[0], costs) || !Approach(entry, costs, reach, out FVector floor, out float walk, button)) continue;
                _wall = way;
                return Begin(AiErrand.Device, entry, button, floor, SpyAiK.WallScore, now, walk);
            }
        }

        return 0f;
    }

    private protected override bool StillWorthPressing(SInterrupteur button) =>
        _wall is { } wall && World.DoorEvents.Reaches(button.Event, wall.Boards[0].Tag) ? wall.Closed : base.StillWorthPressing(button);

    /// <summary>Some open terminal that cannot be walked to now can be once <paramref name="wall"/> is down.</summary>
    private bool OpensATerminal(SGamePlayObject wall, float[] costs)
    {
        foreach (SComputerObjectiveTrigger t in World.Terminals)
        {
            if (!t.bActive || t.bLocked || World.IsTaken(t) || !UseSpot(t, out FVector floor, out _)) continue;
            int node = Follower.Graph.NearestNode(floor);
            if (node >= 0 && !float.IsFinite(costs[node]) && World.WallsBefore(Follower.Graph.NearestNode(Pawn.Location, Pawn.CollisionHeight), node).Contains(wall)) return true;
        }

        return false;
    }
}
