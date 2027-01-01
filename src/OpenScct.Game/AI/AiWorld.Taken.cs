using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>A terminal just lost and a disk just picked up: everybody is told, and the spy is still near (docs/AI.md, "Alarms").</summary>
public sealed partial class AiWorld
{
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a spy with this many disks is the one to get")]
    private const int ManyDisks = 2;

    private readonly HashSet<SComputerObjectiveTrigger> _hacking = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SDisk, FVector> _disksOut = new(ReferenceEqualityComparer.Instance);

    /// <summary>Disk Hunt is being played.</summary>
    internal bool DiskHunt => Level.Info.Game?.GameReplicationInfo is { GameMode: EGameMode.GM_DiskHunt };

    /// <summary>The disks a spy carries, as the score list shows them to everybody. 0 outside Disk Hunt.</summary>
    internal int DisksOf(Pawn? spy) => DiskHunt && spy is SPawnAttaque { Health: > 0 } carrier ? carrier.Disks.Count : 0;

    private void WatchTaken()
    {
        foreach (SComputerObjectiveTrigger terminal in _terminals)
        {
            if (terminal.bTriggering && !terminal.bDeleteMe) _hacking.Add(terminal);
            else if (_hacking.Remove(terminal) && !terminal.bDeleteMe && IsTaken(terminal)) RaiseAlarm(terminal, terminal.Location);
        }

        if (!DiskHunt) return;
        foreach (SObjectiveTrigger t in _triggers)
        {
            if (t is not SDisk disk) continue;
            if (!disk.bDeleteMe && disk.bActive && !disk.bHidden)
            {
                _disksOut[disk] = disk.Location;
                continue;
            }

            // One call for each carrier, so that it moves on with him from disk to disk.
            if (_disksOut.Remove(disk, out FVector from) && disk.ControllerWhoTakesIt is { bDeleteMe: false, Pawn: SPawnAttaque { Health: > 0 } carrier } spy)
            {
                RaiseAlarm(spy, from);
                if (CallOf(spy) is { } call) call.Weight = carrier.Disks.Count;
            }
        }

        foreach (AlarmCall call in _calls)
        {
            if (call is { Open: true, Source: SPlayerController spy } && DisksOf(spy.Pawn) == 0) CloseAlarm(call, found: true);
        }
    }

    /// <summary>The calls in the order they are answered: the spy with the most disks first, the others as they came.</summary>
    private List<AlarmCall> ByWeight()
    {
        _weighed.Clear();
        _weighed.AddRange(_calls);
        for (int i = 1; i < _weighed.Count; i++)
        {
            AlarmCall call = _weighed[i];
            int at = i;
            for (; at > 0 && _weighed[at - 1].Weight < call.Weight && call.Weight >= ManyDisks; at--) _weighed[at] = _weighed[at - 1];
            _weighed[at] = call;
        }

        return _weighed;
    }

    private readonly List<AlarmCall> _weighed = new();
}
