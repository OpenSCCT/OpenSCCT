using System;
using System.Globalization;
using System.Text;
using OpenScct.Core;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>What a host can set about one bot's play (docs/AI.md, "Traits"). The numbers are saved and sent: new ones go at the end.</summary>
public enum AiTrait : byte
{
    Aim = 0,
    Reaction = 1,
    Awareness = 2,
    Aggression = 3,
    Patience = 4,
    Caution = 5,
    Teamwork = 6,
    Curiosity = 7,
    Composure = 8,
    Objective = 9,
    Hunting = 10,
    Holding = 11,
    Stealth = 12,
    Gadgets = 13,
    Vision = 14,
    CloseCombat = 15,
    Traps = 16,
    BlindFire = 17,
}

/// <summary>
/// The traits a host set for one bot, 0 to 100 each. One that is not set follows the bot's skill and play style, so a bot
/// without any plays as it always has. Nothing here changes what a bot may know. A value type: profiles compare by it.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "Bot play choice: OpenSCCT's own traits, no game values")]
public readonly record struct AiTraits
{
    public const int Count = 18, Least = 0, Most = 100, Middle = 50;

    // A byte a trait: its value plus one, 0 where it is not set.
    private readonly ulong _a, _b, _c;

    private AiTraits(ulong a, ulong b, ulong c)
    {
        _a = a;
        _b = b;
        _c = c;
    }

    public static AiTraits None => default;

    public bool IsEmpty => (_a | _b | _c) == 0;

    /// <summary>The value set for <paramref name="trait"/>, or null.</summary>
    public int? this[AiTrait trait]
    {
        get
        {
            int at = (int)trait;
            if (at >= Count) return null;
            ulong word = (at >> 3) switch { 0 => _a, 1 => _b, _ => _c };
            int stored = (int)((word >> ((at & 7) * 8)) & 0xFF);
            return stored == 0 ? null : stored - 1;
        }
    }

    /// <summary>These traits with <paramref name="trait"/> at <paramref name="value"/> (brought into range), or not set.</summary>
    public AiTraits With(AiTrait trait, int? value)
    {
        int at = (int)trait;
        if (at >= Count) return this;
        int shift = (at & 7) * 8;
        ulong clear = ~(0xFFul << shift), set = value is { } v ? (ulong)(Math.Clamp(v, Least, Most) + 1) << shift : 0;
        return (at >> 3) switch
        {
            0 => new((_a & clear) | set, _b, _c),
            1 => new(_a, (_b & clear) | set, _c),
            _ => new(_a, _b, (_c & clear) | set),
        };
    }

    /// <summary>The trait does something for a bot of <paramref name="team"/> (0 spies, 1 mercs).</summary>
    public static bool Applies(AiTrait trait, int team) => trait switch
    {
        AiTrait.Stealth => team == 0,
        AiTrait.Holding or AiTrait.Traps or AiTrait.BlindFire => team == 1,
        _ => (int)trait < Count,
    };

    /// <summary>Only what does something for <paramref name="team"/>.</summary>
    public AiTraits For(int team)
    {
        AiTraits kept = this;
        for (int i = 0; i < Count; i++)
        {
            if (!Applies((AiTrait)i, team)) kept = kept.With((AiTrait)i, null);
        }

        return kept;
    }

    /// <summary>-1 to 1 round the middle, and 0 where the trait is not set.</summary>
    public float Lean(AiTrait trait) => this[trait] is { } v ? (v - Middle) / (float)Middle : 0f;

    /// <summary>A half at 0, 1 in the middle and where the trait is not set, 2 at 100.</summary>
    public float Factor(AiTrait trait) => this[trait] is null ? 1f : SvmMath.Exp(0.6931472f * Lean(trait));

    // ---- presets ---------------------------------------------------------------------------------------------

    /// <summary>The traits a skill sets. The others follow the style, or stand in the middle.</summary>
    public static bool FollowsSkill(AiTrait trait) => trait is AiTrait.Aim or AiTrait.Reaction or AiTrait.Awareness or AiTrait.Teamwork or
        AiTrait.Stealth or AiTrait.Gadgets or AiTrait.CloseCombat or AiTrait.BlindFire;

    public static bool FollowsStyle(AiTrait trait, int team) => trait is AiTrait.Aggression or AiTrait.Curiosity or AiTrait.Teamwork or AiTrait.Gadgets ||
        trait == AiTrait.Patience && team == 1;

    /// <summary>
    /// Where the slider of a trait nobody set stands for a bot of this skill and style: the value that plays closest to
    /// it. A null style is the match's own pick.
    /// </summary>
    public static int Preset(AiTrait trait, int team, AiSkill skill, AiStyle? style)
    {
        AiPersonality usual = AiPersonality.Usual(style);
        int bySkill = 25 * ((int)skill + 1);
        AiDifficulty difficulty = AiDifficulty.For(skill);
        // In fives, as the sliders step.
        return 5 * (int)MathF.Round(0.2f * trait switch
        {
            AiTrait.Aggression => Round((usual.Aggression - 0.5f) * 100f),
            AiTrait.Curiosity => Round((usual.Curiosity - 0.5f) * 100f),
            AiTrait.Patience when team == 1 => Round(Middle + (Middle * MathF.Log2(usual.Patience))),
            AiTrait.Teamwork => ValueOf(difficulty.Teamwork * usual.Teamwork, 0f, d => d.Teamwork),
            AiTrait.Gadgets => ValueOf(difficulty.GadgetUse * usual.Utility, AiK.MinGadgetUse, d => d.GadgetUse),
            _ => FollowsSkill(trait) ? bySkill : Middle,
        });

        static int Round(float v) => Math.Clamp((int)MathF.Round(v), Least, Most);
    }

    /// <summary>The value of this bot's trait: what was set, else its preset.</summary>
    public int Value(AiTrait trait, int team, AiSkill skill, AiStyle? style) => this[trait] ?? Preset(trait, team, skill, style);

    private static readonly AiDifficulty[] s_skills =
        [AiDifficulty.For(AiSkill.Easy), AiDifficulty.For(AiSkill.Normal), AiDifficulty.For(AiSkill.Hard), AiDifficulty.For(AiSkill.Expert)];

    /// <summary>
    /// A number of the skills at <paramref name="value"/>: Easy's at 25, Normal's at 50, Hard's at 75 and Expert's at
    /// 100, in between in proportion, and <paramref name="none"/> at 0.
    /// </summary>
    internal static float Between(int value, float none, Func<AiDifficulty, float> knob)
    {
        int at = Math.Clamp(value, Least, Most);
        int step = Math.Min(at / 25, 3);
        float low = step == 0 ? none : knob(s_skills[step - 1]);
        return SvmMath.Lerp(low, knob(s_skills[step]), (at - (step * 25)) / 25f);
    }

    /// <summary>The value <see cref="Between"/> gives <paramref name="wanted"/> at, for a number that rises with skill.</summary>
    private static int ValueOf(float wanted, float none, Func<AiDifficulty, float> knob)
    {
        for (int v = Least; v < Most; v++)
        {
            if (Between(v, none, knob) >= wanted - 0.005f) return v;
        }

        return Most;
    }

    // ---- effect ----------------------------------------------------------------------------------------------

    /// <summary>The knobs of <paramref name="d"/> with the traits set here in place of the skill's.</summary>
    internal AiDifficulty Apply(AiDifficulty d)
    {
        d = d with { Traits = this };
        if (this[AiTrait.Aim] is { } aim)
        {
            d = d with
            {
                AimErrorDegrees = Between(aim, 14f, k => k.AimErrorDegrees), AimSettledDegrees = Between(aim, 6.5f, k => k.AimSettledDegrees),
                AimSettleSeconds = Between(aim, 2.6f, k => k.AimSettleSeconds), LeadFactor = Between(aim, 0f, k => k.LeadFactor),
            };
        }

        if (this[AiTrait.Reaction] is { } reaction)
        {
            d = d with
            {
                ReactionTime = Between(reaction, 1.3f, k => k.ReactionTime), TurnRateDegrees = Between(reaction, 150f, k => k.TurnRateDegrees),
                DecisionPeriod = Between(reaction, 0.6f, k => k.DecisionPeriod),
            };
        }

        if (this[AiTrait.Awareness] is { } aware)
        {
            d = d with
            {
                SightRange = Between(aware, 1500f, k => k.SightRange), LightThreshold = Between(aware, 0.4f, k => k.LightThreshold),
                FocusHalfAngle = Between(aware, 20f, k => k.FocusHalfAngle), PeripheralFactor = Between(aware, 0.2f, k => k.PeripheralFactor),
                SpotSeconds = Between(aware, 1.6f, k => k.SpotSeconds), HearingScale = Between(aware, 0.45f, k => k.HearingScale),
                SoundThreshold = Between(aware, 0.32f, k => k.SoundThreshold), MemoryHalfLife = Between(aware, 2f, k => k.MemoryHalfLife),
            };
        }

        if (this[AiTrait.Teamwork] is { } team) d = d with { Teamwork = Between(team, 0f, k => k.Teamwork) };
        // No bot is kept from its gadgets altogether: at 0 it hardly reaches for them.
        if (this[AiTrait.Gadgets] is { } gadgets) d = d with { GadgetUse = Between(gadgets, AiK.MinGadgetUse, k => k.GadgetUse) };
        if (this[AiTrait.Stealth] is { } stealth) d = d with { Stealth = Between(stealth, 0.05f, k => k.Stealth) };
        if (this[AiTrait.CloseCombat] is { } close) d = d with { MeleeUse = Between(close, 0f, k => k.MeleeUse) };
        // The leanings weigh the choices by 0.1 to 0.35. An Easy bot's own noise of 0.35 would hide what the host asked for.
        if (LeansChoices) d = d with { DecisionNoise = MathF.Min(d.DecisionNoise, AiK.SetDecisionNoise) };
        if (this[AiTrait.Patience] is not null) d = d with { SearchSeconds = d.SearchSeconds * Factor(AiTrait.Patience) };
        return d;
    }

    /// <summary>A trait that leans the bot's choices one way or the other is set, off the middle.</summary>
    private bool LeansChoices => Lean(AiTrait.Aggression) != 0f || Lean(AiTrait.Caution) != 0f || Lean(AiTrait.Curiosity) != 0f ||
        Lean(AiTrait.Objective) != 0f || Lean(AiTrait.Hunting) != 0f || Lean(AiTrait.Holding) != 0f || Lean(AiTrait.Composure) != 0f;

    /// <summary>The leanings of <paramref name="p"/> with the traits set here in place of the style's.</summary>
    internal AiPersonality Apply(AiPersonality p)
    {
        if (this[AiTrait.Aggression] is { } aggression) p = p with { Aggression = 0.5f + (aggression / 100f) };
        if (this[AiTrait.Curiosity] is { } curiosity)
        {
            float wanted = 0.5f + (curiosity / 100f);
            // A curious one looks sooner (AiPersonality.Create).
            p = p with { Curiosity = wanted, ScanDelay = p.ScanDelay * p.Curiosity / wanted };
        }

        if (this[AiTrait.Patience] is not null) p = p with { Patience = Factor(AiTrait.Patience) };
        // These two set the skill's knob: the style does not change it a second time.
        if (this[AiTrait.Teamwork] is not null) p = p with { Teamwork = 1f };
        if (this[AiTrait.Gadgets] is not null) p = p with { Utility = 1f };
        return p;
    }

    // ---- text ------------------------------------------------------------------------------------------------

    /// <summary>A letter and two hex digits for each trait set, in their order; "" for none.</summary>
    public string ToText()
    {
        if (IsEmpty) return string.Empty;
        var text = new StringBuilder(Count * 3);
        for (int i = 0; i < Count; i++)
        {
            if (this[(AiTrait)i] is { } v) text.Append((char)('a' + i)).Append(v.ToString("x2", CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    /// <summary>Reads <see cref="ToText"/>. A trait this version does not know is passed over, and a value out of range is brought into it.</summary>
    public static AiTraits Parse(string? text)
    {
        AiTraits traits = default;
        text ??= string.Empty;
        for (int i = 0; i + 3 <= text.Length; i += 3)
        {
            int at = text[i] - 'a';
            if (at is >= 0 and < Count && int.TryParse(text.AsSpan(i + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int v))
                traits = traits.With((AiTrait)at, v);
        }

        return traits;
    }
}
