using System.Collections.Generic;
using OpenScct.Core.Engine;

namespace OpenScct.Game.Modes;

/// <summary>
/// The switches of a practice server (spec/reloaded/FEATURES.md rl:net.practice): <c>!tank</c> for no damage,
/// <c>!infinite</c> for ammunition, gadget charges and mask air. Clients need this level service too, because
/// ammunition is spent on the player's own machine.
/// </summary>
public sealed class PracticeRules
{
    private readonly HashSet<Controller> _tanks = new();
    private GameReplicationInfo? _resourceInfo;

    /// <summary>True in a practice round: a living player's gear change goes on at once.</summary>
    public bool On { get; set; }

    /// <summary>The resource rule used until the round's replicated game rules exist.</summary>
    public bool InfiniteResources { get; set; } = true;

    /// <summary>Turns <c>!tank</c> on or off for a player.</summary>
    public void SetTank(Controller controller, bool on)
    {
        if (on)
        {
            _tanks.Add(controller);
        }
        else
        {
            _tanks.Remove(controller);
        }
    }

    /// <summary>Whether a player has <c>!tank</c> on.</summary>
    public bool IsTank(Controller controller) => _tanks.Contains(controller);

    /// <summary>Clears the player switches and restores the default resource rule for a new round.</summary>
    public void Clear()
    {
        _tanks.Clear();
        InfiniteResources = true;
        _resourceInfo = null;
    }

    /// <summary>
    /// True drops a damage call. A tank still takes its own suicide, so <c>!kill</c> and resigning work.
    /// </summary>
    public bool IgnoresDamage(Controller victim, SDamageType damageType) =>
        damageType != SDamageType.Suicided && _tanks.Contains(victim);

    /// <summary>The practice rules of <paramref name="actor"/>'s level, or null when it has none.</summary>
    public static PracticeRules? Of(Actor actor) => actor.XLevel?.GetService<PracticeRules>();

    /// <summary>Whether <paramref name="actor"/>'s level is a practice round (<see cref="On"/>).</summary>
    public static bool IsOn(Actor actor) => Of(actor)?.On == true;

    /// <summary>Whether ammunition, gadget charges and mask air are unlimited in this level now.</summary>
    public static bool ResourcesInfinite(Actor actor)
    {
        if (Of(actor) is not { On: true } rules) return false;
        // A client can receive the GRI before LevelInfo's reference to it. Use it as soon as it arrives.
        if (actor.XLevel?.Info.GRI is { bDeleteMe: false } linked) rules._resourceInfo = linked;
        if (rules._resourceInfo is null || rules._resourceInfo.bDeleteMe)
        {
            rules._resourceInfo = null;
            if (actor.XLevel is { } level)
                foreach (GameReplicationInfo info in level.AllActors<GameReplicationInfo>())
                    if (!info.bDeleteMe) { rules._resourceInfo = info; break; }
        }
        return rules._resourceInfo is { } gri ? !gri.PracticeFiniteResources : rules.InfiniteResources;
    }
}
