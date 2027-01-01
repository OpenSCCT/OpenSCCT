using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Physics;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The server's grenade flies on unseen behind the stand-in. Once it leaves the path the stand-in took, because it
// bounced off a player for example, the stand-in moves over to it.
public partial class SProjGrenade
{
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: how long the server sends the flight of a grenade that bounced off a player or a mover")]
    private const float DeflectionSendTime = 0.25f;

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: farther than two machines' bounces of one throw lie apart")]
    private const float SamePathDistance = 10f;

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: a stand-in farther off than this jumps, because a slide would show")]
    private const float SlideDistance = 150f;

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: how long a stand-in slides over to the server's grenade")]
    private const float SlideTime = 0.1f;

    /// <summary>Ticks by which the arrival of the server's news may shift.</summary>
    private const int PathSlack = 3;

    private static readonly int PathLength = (int)(StandInTimeout * Sim.Hz) + (2 * PathSlack);

    private FVector[] _path = [];
    private int _pathEnd;
    private int _pathAt;
    private bool _leads;
    private FVector _slideFrom;
    private float _slideLeft;
    private float _sendFlightFor;

    /// <summary>False for the unseen grenade whose bounce the stand-in has already sounded.</summary>
    private bool BounceIsHeard => _shownInstead is null || _leads;

    /// <summary>
    /// Server: a client cannot foresee a bounce off a player or a mover, because it sees them at another place. So the
    /// clients get the flight for a moment.
    /// </summary>
    private protected void SendDeflection(Actor? hit)
    {
        if (Role == ENetRole.ROLE_Authority && hit is Pawn or Mover)
        {
            bUpdateSimulatedPosition = true;
            _sendFlightFor = DeflectionSendTime;
        }
    }

    private void TickPath(float deltaSeconds)
    {
        if (_sendFlightFor > 0f)
        {
            _sendFlightFor -= deltaSeconds;
            bUpdateSimulatedPosition = _sendFlightFor > 0f;
        }

        if (IsStandIn)
        {
            _path[_pathEnd++ % PathLength] = Location;
        }
        else if (_shownInstead is { bDeleteMe: false } shown)
        {
            _pathAt++;
            if (!_leads && shown.PathDistance(Location, _pathAt) > SamePathDistance)
            {
                TakeTheLead(shown);
            }

            if (_leads)
            {
                Lead(shown, deltaSeconds);
            }
        }
    }

    /// <summary>The step of the stand-in's path nearest to <paramref name="place"/>.</summary>
    private int NearestStep(FVector place)
    {
        int nearest = _pathEnd - 1;
        for (int step = System.Math.Max(0, _pathEnd - PathLength); step < _pathEnd; step++)
        {
            if (FVector.DistSquared(_path[step % PathLength], place) < FVector.DistSquared(_path[nearest % PathLength], place))
            {
                nearest = step;
            }
        }

        return nearest;
    }

    private float PathDistance(FVector place, int step)
    {
        int first = System.Math.Clamp(step - PathSlack, System.Math.Max(0, _pathEnd - PathLength), _pathEnd - 1);
        int last = System.Math.Clamp(step + PathSlack, first, _pathEnd - 1);
        float nearest = float.MaxValue;
        for (int i = first; i <= last; i++)
        {
            nearest = System.Math.Min(nearest, FVector.DistSquared(_path[i % PathLength], place));
        }

        return SvmMath.Sqrt(nearest);
    }

    private void TakeTheLead(SProjGrenade shown)
    {
        _leads = true;
        FVector offset = shown.Location - Location;
        if (!shown.bHidden && offset.Size() <= SlideDistance)
        {
            _slideFrom = offset;
            _slideLeft = SlideTime;
        }

        shown.SetPhysics(EPhysics.PHYS_None);
        shown.bCollideWorld = false;
        shown.Show();
    }

    private void Lead(SProjGrenade shown, float deltaSeconds)
    {
        _slideLeft = System.Math.Max(0f, _slideLeft - deltaSeconds);
        shown.SetLocation(Location + (_slideFrom * (_slideLeft / SlideTime)));
        shown.Velocity = Velocity;
        shown.ProjectileSpeed = ProjectileSpeed;
    }
}
