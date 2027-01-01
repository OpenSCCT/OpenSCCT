using OpenScct.Provenance;

namespace OpenScct.Core.Engine;

// For map loaders only, before the begin-play passes. Base, Owner and Attached are plain serialized properties in a map
// file, so loading them sends no GainedChild, Attach or BaseChange event.
public abstract partial class Actor
{
    /// <summary>Sets <see cref="Owner"/> as a map load does: no LostChild or GainedChild event.</summary>
    [Provenance(ProvenanceKind.Estimated, "UE2 map load: Owner is a serialized property; no events run")]
    public void SetLoadedOwner(Actor? LoadedOwner) => Owner = LoadedOwner;

    /// <summary>
    /// Sets <see cref="Base"/> without events and keeps the base's <see cref="Attached"/> list in step. Returns false
    /// for a base that would make a loop.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "UE2 map load: Base and Attached are serialized properties; no events run")]
    public bool SetLoadedBase(Actor? LoadedBase)
    {
        for (Actor? loop = LoadedBase; loop is not null; loop = loop.Base)
        {
            if (ReferenceEquals(loop, this))
            {
                return false;
            }
        }

        if (ReferenceEquals(LoadedBase, Base))
        {
            return true;
        }

        if (Base is not null && !Base.bWorldGeometry)
        {
            Base.Attached.Remove(this);
        }

        Base = LoadedBase;
        if (LoadedBase is not null && !LoadedBase.bWorldGeometry && !LoadedBase.Attached.Contains(this))
        {
            LoadedBase.Attached.Add(this);
        }

        return true;
    }
}
