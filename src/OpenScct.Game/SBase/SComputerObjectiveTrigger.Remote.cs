using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Objectives;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The terminal's side of a hack from a distance (docs/REMOTE-HACKING.md). It uses the terminal's own start, stop and
// take, so messages, radar, alarms and the objective see an ordinary hack. Server only.
public partial class SComputerObjectiveTrigger
{
    private readonly List<SPawnAttaque> _remoteHackers = new();
    private bool _remoteRun;
    private float _remoteRest;

    /// <summary>The least a whole hack takes from the nearest zone (s), however short the map's own time by hand is.</summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent Mission.fPercentPerSecHack 4.0: 25 s for 100 %")]
    public const int RemoteSeconds = 25;

    /// <summary>Seconds of the terminal's own time that one second of work in the nearest zone is worth.</summary>
    public float RemoteRate
    {
        get
        {
            int extra = SGameInfo.ExtraHackSeconds(Level);
            return DominationCaptureTime / (float)(SvmMath.Max(DominationCaptureTime - extra, RemoteSeconds) + extra);
        }
    }

    /// <summary>One or more spies hack this terminal from a distance.</summary>
    public bool RemotelyHacked => _remoteHackers.Count > 0;

    internal void BeginRemoteHack(SPawnAttaque spy)
    {
        _remoteHackers.Add(spy);
        if (_remoteHackers.Count > 1)
        {
            return;
        }

        ControllerWhoTakesIt = spy.Controller as PlayerController;
        if (CaptureTime == 0)
        {
            CaptureTime = 1;
        }

        _remoteRun = true;
        eventTriggering(true);
        DeltaCaptureTime = _remoteRest;
    }

    /// <summary>One spy's share of a tick. Several spies add up, as each of Double Agent's downloads for the same total.</summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent 0x10d975c0: rate x time x zone, for every spy whose unit is on the objective (0x10d99710)")]
    internal void AdvanceRemoteHack(SPawnAttaque spy, float seconds)
    {
        if (!bTriggering || !_remoteHackers.Contains(spy))
        {
            return;
        }

        DeltaCaptureTime += seconds;
        if (DeltaCaptureTime < CaptureTime)
        {
            return;
        }

        ControllerWhoTakesIt = spy.Controller as PlayerController;
        eventTakeObjective();
        DropRemoteHackers();
        eventTriggering(false);
        EndRemoteRun();
    }

    internal void EndRemoteHack(SPawnAttaque spy)
    {
        if (!_remoteHackers.Remove(spy))
        {
            return;
        }

        if (_remoteHackers.Count > 0)
        {
            ControllerWhoTakesIt = _remoteHackers[0].Controller as PlayerController;
            return;
        }

        int kept = SvmMath.Max(CaptureTime - SvmMath.Trunc(DeltaCaptureTime), Objectives.K.MinKeptCaptureTime);
        if (bTriggering)
        {
            eventTriggering(false);
            // The other console's own rule may forget the run. From a distance it always counts.
            CaptureTime = kept;
        }

        _remoteRun = false;
    }

    /// <summary>Ends every spy's hack without a word: the terminal was taken, locked or reset.</summary>
    internal bool DropRemoteHackers()
    {
        if (_remoteHackers.Count == 0)
        {
            return false;
        }

        foreach (SPawnAttaque spy in _remoteHackers)
        {
            if (ReferenceEquals(spy.RemoteHackTarget, this))
            {
                spy.RemoteHackTarget = null;
                spy.RemoteHack = default;
            }
        }

        _remoteHackers.Clear();
        return true;
    }

    // The seconds of the run that ends, and the part of a second the whole-second CaptureTime cannot hold.
    private float RunSeconds()
    {
        float run = _remoteRun ? DeltaCaptureTime : Level.TimeSeconds - fHackStartTime;
        _remoteRest = _remoteRun ? run - SvmMath.Trunc(run) : 0f;
        _remoteRun = false;
        return run;
    }

    private void EndRemoteRun()
    {
        _remoteRun = false;
        _remoteRest = 0f;
        DeltaCaptureTime = 0f;
    }
}
