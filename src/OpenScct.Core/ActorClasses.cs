using System;
using OpenScct.Core.Engine;

namespace OpenScct.Core;

/// <summary>
/// A group of actor classes for <see cref="Level.ActorsOf"/>. The test may look at the managed class only: an actor
/// is asked once, when it joins the list.
/// </summary>
public sealed class ActorClasses(Predicate<Actor> includes)
{
    public Predicate<Actor> Includes { get; } = includes;
}
