using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The thrower's own client shows a stand-in from the moment of the throw. The server's grenade arrives a round trip
// later and flies unseen behind it, and the stand-in goes when that grenade goes.
public partial class SProjGrenade
{
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: how long a stand-in flies without the server's grenade, longer than any playable round trip and shorter than the fastest refire")]
    private const float StandInTimeout = 1.5f;

    private bool _hasGrenade;
    private SProjGrenade? _shownInstead;
    private (float? Volume, float Radius)? _copiedLaunchSound;

    private protected bool IsStandIn { get; private set; }

    /// <summary>A stand-in, and the grenade behind it, touch nobody. The server decides what the grenade hits.</summary>
    private protected bool TouchesActors => !IsStandIn && _shownInstead is null;

    /// <summary>Makes a grenade thrown on a client a stand-in. It bounces off the world and does nothing else.</summary>
    internal void BecomeStandIn()
    {
        IsStandIn = true;
        _path = new FVector[PathLength];
        _path[_pathEnd++] = Location;
        Role = ENetRole.ROLE_SimulatedProxy;
        RemoteRole = ENetRole.ROLE_None;
        SetCollision(false, false, false);
        SetTimer(StandInTimeout, false);
    }

    /// <summary>
    /// The launch sound, which the thrower's machine plays itself. A copy of the server's grenade does not know its
    /// thrower yet and waits for <see cref="PostNetBeginPlay"/>.
    /// </summary>
    private protected void PlayLaunchSound(float? volume, float radius)
    {
        if (Role < ENetRole.ROLE_Authority)
        {
            _copiedLaunchSound = (volume, radius);
            return;
        }

        PlayOwnedSound(SoundLaunch, ESoundSlot.SLOT_None, volume, false, radius, Attenuate: true);
    }

    private void ArriveOnClient()
    {
        if (FindStandIn() is { } shown)
        {
            shown._hasGrenade = true;
            shown.SetTimer(0f, false);
            _shownInstead = shown;
            _pathAt = shown.NearestStep(Location);
            Hide();
        }
        else if (_copiedLaunchSound is { } sound)
        {
            PlaySound(SoundLaunch, ESoundSlot.SLOT_None, sound.Volume, false, sound.Radius);
        }
    }

    /// <summary>The oldest stand-in of this thrower that waits for a grenade of this class.</summary>
    private SProjGrenade? FindStandIn()
    {
        if (Owner is null || XLevel is null)
        {
            return null;
        }

        foreach (SProjGrenade other in XLevel.AllActors<SProjGrenade>())
        {
            if (other is { IsStandIn: true, _hasGrenade: false, bDeleteMe: false } && ReferenceEquals(other.Owner, Owner) &&
                other.GetType() == GetType())
            {
                return other;
            }
        }

        return null;
    }

    /// <summary>A client's grenade is over. A stand-in only disappears, because the server's grenade still looks for it.</summary>
    private protected void EndCopy()
    {
        if (IsStandIn)
        {
            SetPhysics(EPhysics.PHYS_None);
            Hide();
        }
        else
        {
            Destroy();
        }
    }

    private protected virtual void Hide()
    {
        bHidden = true;
        SetCollision(false, false, false);
    }

    private protected virtual void Show() => bHidden = false;

    protected override void Destroyed()
    {
        _shownInstead?.Destroy();
        base.Destroyed();
    }
}
