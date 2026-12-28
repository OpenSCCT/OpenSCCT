using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

/// <summary>
/// Where this pawn was during the last second on the server (OpenSCCT). A call from a lagging owner is about bodies as
/// he saw them, so the checks on owner calls accept any of these places (OwnerCallGuard).
/// </summary>
[Provenance(ProvenanceKind.Estimated, "OpenSCCT server checks; the original applies owner calls as they arrive")]
public partial class SBasePawn
{
    private const int RecentPlaces = 16;
    private const int RecentTicks = 4;

    private FVector[]? _recent;
    private int _recentCount;
    private int _recentTick;
    private float _downSince = float.MaxValue;

    /// <summary>The number of places <see cref="RecentPlace"/> knows: the present one and those of the last second.</summary>
    internal int RecentPlaceCount => 1 + System.Math.Min(_recentCount, RecentPlaces);

    /// <summary>Place 0 is the present one. The others are up to a second old, newest first.</summary>
    internal FVector RecentPlace(int i) => i == 0 ? Location : _recent![(_recentCount - i) % RecentPlaces];

    /// <summary>True when the pawn has been knocked down for longer than a call can be under way.</summary>
    internal bool HasBeenDownFor(float seconds) => Combat.OwnerCallGuard.Now(this) - _downSince > seconds;

    private void RecordRecentPlace()
    {
        if (Role != ENetRole.ROLE_Authority || Level.NetMode == ENetMode.NM_Standalone)
        {
            return;
        }

        if (Controller is not SPlayerController { IsKnockedDown: true })
        {
            _downSince = float.MaxValue;
        }
        else if (_downSince == float.MaxValue)
        {
            _downSince = Combat.OwnerCallGuard.Now(this);
        }

        if (_recentTick++ % RecentTicks == 0)
        {
            _recent ??= new FVector[RecentPlaces];
            _recent[_recentCount % RecentPlaces] = Location;
            _recentCount++;
        }
    }
}
