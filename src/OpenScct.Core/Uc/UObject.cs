using OpenScct.Core.Uc;

namespace OpenScct.Core;

/// <summary>
/// Base of every UnrealScript object (Core.Object). The constructor runs <see cref="SetDefaults"/> once. Field
/// initializers of every class run before it and constructor bodies after it, so a hand-written constructor can still
/// adjust values.
/// </summary>
public partial class UObject
{
    protected UObject()
    {
        SetDefaults();
    }

    /// <summary>
    /// Assigns the class defaults. Each generated class calls <c>base.SetDefaults()</c>, then sets what differs from
    /// its parent. Runs before any subclass constructor body.
    /// </summary>
    protected virtual void SetDefaults()
    {
    }

    /// <summary>Generated metadata of the object's UnrealScript class (fields, functions, states, replication).</summary>
    public virtual UcClassInfo GetUcClass() => UcMeta.Class;
}
