using OpenScct.Core.Engine;

namespace OpenScct.Content.Actors;

/// <summary>
/// Stands in for a placed actor whose class has no C# class. It keeps the map record and the class defaults, so the
/// actor has its place in the level and its state can be read. It has no behaviour.
/// </summary>
public sealed class UnportedActor : Actor
{
    /// <summary>The original <c>Package.Class</c>.</summary>
    public string ClassPath { get; internal set; } = string.Empty;

    /// <summary>The map record this actor was created from.</summary>
    public ActorRecord? Record { get; internal set; }

    /// <summary>The effective defaults of its class from <c>sim/classes.json</c>, or null when the map has none.</summary>
    public PropBag? ClassDefaults { get; internal set; }

    /// <summary>
    /// The effective value of one original property: the record's value overlaid on the class default
    /// (<see cref="ClassTable.Overlay"/>). Null when neither has one.
    /// </summary>
    public PropValue? GetEffective(string name)
    {
        PropValue value = default;
        bool stored = Record is not null && Record.Props.TryGetValue(name, out value);
        if (ClassDefaults is not null && ClassDefaults.TryGetValue(name, out PropValue d))
        {
            return stored ? ClassTable.Overlay(d, value) : d;
        }

        return stored ? value : null;
    }

    public override string ToString() => $"{ClassPath}#{ActorId}";
}
