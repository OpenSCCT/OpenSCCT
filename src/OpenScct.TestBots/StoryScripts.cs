using System;
using System.Collections.Generic;
using OpenScct.Game.SBase;

namespace OpenScct.TestBots;

/// <summary>
/// The 2v2 bot scripts for SteeE Story and the round end each leads to:
/// <list type="bullet">
/// <item><c>spies</c>: the spies hack every terminal and the mercs never fire. Spies win (END_STORY).</item>
/// <item><c>mercs</c>: the spies keep walking to the mercs, who shoot on sight. Mercs win (END_TEAMDEATH).</item>
/// <item><c>timeout</c>: both sides stay at their spawns. Mercs win (END_TIMEOUT).</item>
/// </list>
/// </summary>
public static class StoryScripts
{
    public static readonly string[] Names = ["spies", "mercs", "timeout"];

    /// <summary>The four bots of <paramref name="script"/>.</summary>
    public static IReadOnlyList<BotSpec> Bots(string script) => script switch
    {
        "spies" => BotMatchSettings.TwoVersusTwo(i => new SpyBrain(SpyScript.HackShare(i)), i => new MercBrain(MercScript.Guard(i, holdFire: true))),
        "mercs" => BotMatchSettings.TwoVersusTwo(i => new SpyRaidBrain(i), _ => new MercBrain(MercScript.HoldGround)),
        "timeout" => BotMatchSettings.TwoVersusTwo(_ => new SpyBrain(SpyScript.StayHome), _ => new MercBrain(MercScript.StayHome)),
        _ => throw new ArgumentOutOfRangeException(nameof(script), script, "Unknown bot script."),
    };

    /// <summary>The winning team and reason <paramref name="script"/> leads to.</summary>
    public static (int Team, EEndReason Reason) Expected(string script) => script switch
    {
        "spies" => (0, EEndReason.END_STORY),
        "mercs" => (1, EEndReason.END_TEAMDEATH),
        "timeout" => (1, EEndReason.END_TIMEOUT),
        _ => throw new ArgumentOutOfRangeException(nameof(script), script, "Unknown bot script."),
    };
}
