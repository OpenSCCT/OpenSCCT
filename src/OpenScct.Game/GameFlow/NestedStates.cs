using System;
using System.Collections.Generic;
using System.Reflection;
using OpenScct.Core;

namespace OpenScct.Game.GameFlow;

/// <summary>
/// Collects the states a class declares as nested <see cref="ActorState"/> classes with a public static
/// <c>Instance</c>, sorted by name. Partial files can then add states without editing a shared list. Runs once per
/// class.
/// <code>
/// public static new readonly StateTable ClassStates = new(Parent.ClassStates, NestedStates.Of(typeof(MyClass)));
/// </code>
/// </summary>
public static class NestedStates
{
    public static ActorState[] Of(Type owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var states = new List<ActorState>();
        foreach (Type nested in owner.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (!typeof(ActorState).IsAssignableFrom(nested) || nested.IsGenericTypeDefinition)
            {
                continue;
            }

            FieldInfo? field = nested.GetField("Instance", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
            if (field?.GetValue(null) is ActorState state)
            {
                states.Add(state);
            }
        }

        states.Sort(static (a, b) => string.CompareOrdinal(a.Name.ToString(), b.Name.ToString()));
        return states.ToArray();
    }
}
