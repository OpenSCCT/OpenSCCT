using System;
using OpenScct.Game.AI;

namespace OpenScctGame.UI;

/// <summary>
/// The traits Randomize gives a bot (docs/MENUS.md, "Randomize and locks"). Each is drawn round where the bot's skill and play
/// style put it. Two leanings, bold or careful and roaming or staying, move the traits that belong together. Godot-free.
/// </summary>
internal static class BotTraitDraw
{
    // How far a trait usually lies from its preset. A skill stays close to what the bot's skill gives.
    private const float SkillSpread = 7f, PlaySpread = 15f;

    // Only a preset reaches the ends of the scale by itself.
    private const int Lowest = 10, Highest = 90;

    // Two traits that contradict each other are never both high or both low: their sum stays in here.
    private const int LeastSum = 60, MostSum = 140;

    private static readonly (AiTrait A, AiTrait B)[] s_opposites =
    [
        (AiTrait.Aggression, AiTrait.Caution), (AiTrait.Aggression, AiTrait.Patience), (AiTrait.Curiosity, AiTrait.Holding), (AiTrait.Hunting, AiTrait.Holding),
    ];

    /// <summary>The traits of <paramref name="team"/> that are not <paramref name="held"/> drawn anew. The held ones stay as they were set, or not set.</summary>
    public static AiTraits Draw(AiTraits before, int team, AiSkill skill, AiStyle? style, Predicate<AiTrait> held, Random random)
    {
        float bold = Normal(random), roaming = Normal(random);
        AiTraits drawn = before;
        foreach (BotTraitRow row in BotTraitRow.Of(team))
        {
            AiTrait trait = row.Trait;
            float own = Normal(random);
            if (held(trait)) continue;
            bool bySkill = AiTraits.FollowsSkill(trait) && !AiTraits.FollowsStyle(trait, team);
            (float lean, float share) = trait switch
            {
                AiTrait.Aggression => (bold, 0.8f),
                AiTrait.Hunting => (bold, 0.6f),
                AiTrait.CloseCombat or AiTrait.BlindFire => (bold, 0.4f),
                AiTrait.Caution => (bold, -0.8f),
                AiTrait.Patience => (bold, -0.6f),
                AiTrait.Curiosity => (roaming, 0.8f),
                AiTrait.Holding => (roaming, -0.8f),
                AiTrait.Traps => (roaming, -0.4f),
                _ => (0f, 0f),
            };
            float away = ((lean * share) + (own * MathF.Sqrt(1f - (share * share)))) * (bySkill ? SkillSpread : PlaySpread);
            int preset = AiTraits.Preset(trait, team, skill, style);
            drawn = drawn.With(trait, Within(preset + away, Math.Min(Lowest, preset), Math.Max(Highest, preset)));
        }

        foreach ((AiTrait a, AiTrait b) in s_opposites)
        {
            if (!AiTraits.Applies(a, team) || !AiTraits.Applies(b, team)) continue;
            int first = drawn.Value(a, team, skill, style), second = drawn.Value(b, team, skill, style);
            int over = Math.Max(0, first + second - MostSum), under = Math.Max(0, LeastSum - first - second);
            if (over == 0 && under == 0) continue;
            // The second gives way, unless it is held.
            if (!held(b)) drawn = drawn.With(b, second - over + under);
            else if (!held(a)) drawn = drawn.With(a, first - over + under);
        }

        return drawn;
    }

    /// <summary>In fives, as the sliders step. What falls over an end comes back from it, so the ends do not fill up.</summary>
    private static int Within(float value, int least, int most)
    {
        if (value > most) value = most - (value - most);
        if (value < least) value = least + (least - value);
        return Math.Clamp(5 * (int)MathF.Round(value * 0.2f), least, most);
    }

    private static float Normal(Random random)
    {
        float r = MathF.Sqrt(-2f * MathF.Log(1f - random.NextSingle()));
        return Math.Clamp(r * MathF.Cos(MathF.Tau * random.NextSingle()), -2.5f, 2.5f);
    }
}
