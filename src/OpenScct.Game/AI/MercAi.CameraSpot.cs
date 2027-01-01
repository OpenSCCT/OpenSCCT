using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>Where a merc opens the camera network: with a teammate close by or walls around.</summary>
public sealed partial class MercAi
{
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a mate this near with a line to him watches his back (uu)")]
    private const float CamMateRange = 700f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: how far he goes for a sheltered place, straight and by the walk's cost")]
    private const float CamSpotRange = 700f, CamSpotCost = 900f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds until he gives a camera place up")]
    private const float CamSpotSeconds = 12f;

    /// <summary>Places measured per tick and per search, and the distance between them (uu).</summary>
    private const int CamSpotsATick = 3, CamSpotsMost = 120;
    private const float CamSpotApart = 120f, CamSpotReached = 25f;

    private readonly List<int> _camNodes = new();
    private readonly List<FVector> _camTried = new();
    private int _camScan = -1;
    private FVector? _camSpot;
    private float _camSpotAt;

    /// <summary>The sheltered place to go to before opening the cameras.</summary>
    internal FVector? CameraSpot => _camSpot;

    /// <summary>True when this is a good place for the cameras. Else searches on, a few places a tick.</summary>
    internal bool CameraPlace(float now)
    {
        NavGraph graph = Follower.Graph;
        if (_camSpot is { } chosen && (Feet - chosen).Size() < CamSpotReached || MateWatchesBack() ||
            World.Sheltered(graph.NearestNode(Pawn.Location, Pawn.CollisionHeight)))
        {
            _camScan = -1;
            return true;
        }

        if (_camSpot is not null || World.BudgetSpent) return false;
        if (_camScan < 0)
        {
            if (WholeGraphCosts() is not { } costs) return false;
            _camNodes.Clear();
            _camTried.Clear();
            foreach (int node in NodesAround(Pawn.Location, CamSpotRange))
                if (graph.Node(node).Standing && costs[node] <= CamSpotCost) _camNodes.Add(node);
            _camNodes.Sort((a, b) => costs[a].CompareTo(costs[b]) is var c && c != 0 ? c : a.CompareTo(b));
            _camScan = 0;
        }

        for (int measured = 0; measured < CamSpotsATick && _camScan < _camNodes.Count && _camTried.Count < CamSpotsMost; _camScan++)
        {
            FVector floor = graph.Node(_camNodes[_camScan]).Floor;
            bool tried = false;
            foreach (FVector other in _camTried) tried |= (other - floor).SizeSquared() < CamSpotApart * CamSpotApart;
            if (tried) continue;
            measured++;
            _camTried.Add(floor);
            if (!World.Sheltered(_camNodes[_camScan])) continue;
            _camSpot = floor;
            _camSpotAt = now;
            _camScan = -1;
            _postUntil = System.MathF.Max(_postUntil, now + CamSpotSeconds + 3f);
            return false;
        }

        if (_camScan >= _camNodes.Count || _camTried.Count >= CamSpotsMost)
        {
            _camScan = -1;
            _camNext = now + CamPauseSeconds;
        }

        return false;
    }

    /// <summary>True when a standing teammate close by has a line to the merc and is not at the cameras.</summary>
    private bool MateWatchesBack()
    {
        foreach (SPAWNDEFENSE mate in World.Level.DynamicActors<SPAWNDEFENSE>())
        {
            if (ReferenceEquals(mate, Pawn) || mate is not { bDeleteMe: false, Health: > 0, bSleeping: false, bLyingOnGround: false } ||
                (mate.Location - Pawn.Location).SizeSquared() > CamMateRange * CamMateRange ||
                mate.Controller is SPlayerController pc && pc.IsInState(GadgetStates.s_UseObject_CamNetwork)) continue;
            if (World.LineOpen(AiSight.Eye(Pawn), mate.Location)) return true;
        }

        return false;
    }

    /// <summary>Walks to the sheltered place and waits for the view. True when it uses the keys.</summary>
    private bool GoToCameraSpot(float now, ref AiPlan plan)
    {
        if (_camSpot is not { } spot) return false;
        bool about = now - Bot.HurtAt < 8f;
        foreach (AiContact c in Bot.Memory.Contacts) about |= c.Visible || c.Confidence > 0.3f;
        if (about || SettingUp(now) || now - _camSpotAt > CamSpotSeconds)
        {
            DropCameraSpot();
            return false;
        }

        if ((Feet - spot).Size() >= CamSpotReached)
        {
            if (MoveTo(spot, now, ref plan, sneak: false)) return true;
            DropCameraSpot();
            _camNext = now + CamPassSeconds;
            return false;
        }

        LookRound(now, ref plan, _post?.Location ?? spot);
        OpenCameras(now, ref plan);
        return true;
    }

    private void DropCameraSpot()
    {
        _camSpot = null;
        _camScan = -1;
    }
}
