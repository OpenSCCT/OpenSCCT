using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>What a bot asks of its side or tells it, beside what it sees and hears (docs/AI.md, "What they ask for").</summary>
public enum AiRequest : byte
{
    /// <summary>He lies knocked out.</summary>
    Down,

    /// <summary>A spy holds him.</summary>
    Grabbed,

    /// <summary>He is being shot at or beaten and has little health left.</summary>
    Fire,

    /// <summary>An objective is under attack and he cannot get there.</summary>
    Objective,

    /// <summary>A merc stands at the objective he wants.</summary>
    Guarded,

    /// <summary>He is hurt, with no health station near.</summary>
    Heal,

    /// <summary>A mate's back pack holds what he has run out of.</summary>
    Refill,

    /// <summary>He waits under a ledge that takes two.</summary>
    Boost,

    /// <summary>He hangs ready for a mate to climb over him.</summary>
    Hoist,

    /// <summary>He crouches ready to boost the person who came.</summary>
    Lift,

    /// <summary>What he goes for now.</summary>
    Going,

    /// <summary>He comes to help.</summary>
    Answer,

    Thanks,
}

/// <summary>The mark a bot sets beside its words.</summary>
public enum AiMark : byte
{
    Place,
    Boost,
}

/// <summary>Tuning of what the bots ask for.</summary>
[Provenance(ProvenanceKind.Estimated, "Bot play choices: no game values")]
public static class AiRequestK
{
    public const int Kinds = (int)AiRequest.Thanks + 1;

    /// <summary>Two requests of one bot are at least this far apart (s), whatever they are about, unless it cannot wait.</summary>
    public const float AnySeconds = 8f;

    /// <summary>A side's lines are this far apart (s): the ones that cannot wait, and answers and thanks.</summary>
    public const float UrgentLineSeconds = 2f, AnswerLineSeconds = 1f;

    /// <summary>A bot without teamwork asks this much later (s) and this much less often than one with all of it.</summary>
    public const float ShyDelaySeconds = 3f, ShyRest = 1.5f;

    /// <summary>Health under which a bot under fire calls for help, and under which it asks to be healed.</summary>
    public const float LosingHealth = 0.5f, HurtHealth = 0.55f;

    /// <summary>Hit this lately (s) he is under fire; not hit for this long he asks to be healed or for a refill.</summary>
    public const float FireSeconds = 1.5f, QuietSeconds = 4f;

    /// <summary>A health station this near (uu, straight) is quicker than waiting for a mate.</summary>
    public const float StationRange = 1500f;

    /// <summary>A mate farther off than this (uu) is no help.</summary>
    public const float MateRange = 5000f;

    /// <summary>A person farther off than this (uu), or out of sight, gets a mark to find him by.</summary>
    public const float MarkRange = 700f;

    /// <summary>A merc this far from an attacked objective (uu) is too late for it.</summary>
    public const float TooFar = 3500f;

    /// <summary>He tells what he goes for from this far off (uu).</summary>
    public const float GoingRange = 900f;

    /// <summary>From this teamwork on a bot comes when it is asked, and asks for a boost.</summary>
    public const float AnswerTeamwork = 0.25f;

    /// <summary>Asked, he goes this much farther, for this long (s).</summary>
    public const float AskedRange = 1.5f, AskedSeconds = 20f;

    /// <summary>He says so this long after the question (s), and not at all when it is older than the second.</summary>
    public const float AnswerSeconds = 1.2f, AnswerLateSeconds = 6f;

    /// <summary>How often he says thanks.</summary>
    public const float ThanksChance = 0.65f;

    // ---- the boost --------------------------------------------------------------------------------------------------

    /// <summary>He looks for a ledge that takes two this often (s).</summary>
    public const float BoostLookSeconds = 3f;

    /// <summary>He walks this far for one (path, uu).</summary>
    public const float BoostWalk = 3000f;

    /// <summary>What the move is worth in walking (uu), and the share of the way without it that it must save.</summary>
    public const float BoostCost = 900f, BoostSaves = 0.7f;

    /// <summary>He waits this long (s), and a bot with full teamwork this much longer.</summary>
    public const float BoostWaitSeconds = 14f, BoostWaitTeamwork = 10f;

    /// <summary>A person gets this long to come (s) before another bot does.</summary>
    public const float BoostPersonFirst = 6f;

    /// <summary>A person who stands still beside him for this long (s) wants to be boosted himself.</summary>
    public const float BoostStandSeconds = 1.5f;

    /// <summary>The same ledge is not tried again for this long (s), nor any for the second.</summary>
    public const float BoostPlaceRest = 90f, BoostRest = 25f;

    /// <summary>He waits this far out from the ledge's own floor point (uu), so that the partner has the wall.</summary>
    public const float BoostStandOut = 110f;

    /// <summary>One bot asks for the same thing again only after this long (s).</summary>
    public static float Rest(AiRequest kind) => kind switch
    {
        AiRequest.Down or AiRequest.Grabbed => 20f,
        AiRequest.Fire or AiRequest.Objective => 40f,
        AiRequest.Hoist or AiRequest.Lift => 30f,
        AiRequest.Answer => 15f,
        AiRequest.Going or AiRequest.Thanks => 45f,
        _ => 60f,
    };

    /// <summary>Nobody of the side brings the same matter up again for this long (s).</summary>
    public static float MatterRest(AiRequest kind) => kind switch
    {
        AiRequest.Down or AiRequest.Grabbed or AiRequest.Answer => 12f,
        AiRequest.Fire or AiRequest.Hoist or AiRequest.Lift => 20f,
        AiRequest.Thanks => 25f,
        _ => 60f,
    };

    /// <summary>How long a need stands before he brings it up (s).</summary>
    public static float Delay(AiRequest kind) => kind switch
    {
        AiRequest.Down or AiRequest.Grabbed => 0.5f,
        AiRequest.Fire => 0f,
        AiRequest.Guarded or AiRequest.Heal => 4f,
        AiRequest.Refill => 3f,
        _ => 1.5f,
    };

    public static bool Urgent(AiRequest kind) => kind <= AiRequest.Objective;
}

/// <summary>
/// What the bots of one side have asked for lately: nobody repeats it, and one bot at most sees to it.
/// </summary>
internal sealed class AiRequestBoard
{
    internal sealed class Entry(AiController from, AiRequest kind, object about, float time, bool said)
    {
        public AiController From { get; } = from;

        public AiRequest Kind { get; } = kind;

        public object About { get; } = about;

        public float Time { get; } = time;

        /// <summary>It was written in the team chat, so a word in answer makes sense.</summary>
        public bool Said { get; } = said;

        /// <summary>Nobody of the side read it, but an enemy who had tapped the bot did. An answer makes sense to him too.</summary>
        public bool Overheard { get; set; }

        /// <summary>The bot that comes.</summary>
        public AiController? Helper { get; private set; }

        public float HelperSince { get; private set; }

        public bool Answered { get; set; }

        public void TakeBy(AiController helper, float now)
        {
            Helper = helper;
            HelperSince = now;
        }
    }

    private const float Memory = 180f;

    private readonly List<Entry> _entries = new();
    private float _lineAt = -100f;

    public IReadOnlyList<Entry> Entries => _entries;

    /// <summary>The side's last line of any kind is at least <paramref name="seconds"/> old.</summary>
    public bool Quiet(float now, float seconds) => now - _lineAt >= seconds || now < _lineAt;

    public void NoteLine(float now) => _lineAt = now;

    public bool MayAsk(AiController from, AiRequest kind, object about, float now)
    {
        _entries.RemoveAll(e => now - e.Time > Memory || now < e.Time);
        float rest = AiRequestK.Rest(kind) * (1f + (AiRequestK.ShyRest * MathF.Max(0f, 1f - from.Teamwork)));
        foreach (Entry e in _entries)
        {
            float ago = now - e.Time;
            if (ReferenceEquals(e.From, from) && (e.Kind == kind ? ago < rest : ago < AiRequestK.AnySeconds && Plain(kind) && Plain(e.Kind)) ||
                e.Kind == kind && ReferenceEquals(e.About, about) && ago < AiRequestK.MatterRest(kind)) return false;
        }

        return true;

        // Cries for help, the words of a move under way, answers and thanks do not wait for the small talk.
        static bool Plain(AiRequest k) => k is AiRequest.Guarded or AiRequest.Heal or AiRequest.Refill or AiRequest.Boost or AiRequest.Going;
    }

    public Entry Add(AiController from, AiRequest kind, object about, float now, bool said)
    {
        var entry = new Entry(from, kind, about, now, said);
        _entries.Add(entry);
        if (said) _lineAt = now;
        return entry;
    }

    /// <summary>Another bot than <paramref name="bot"/> has just taken this on for the bot that plays <paramref name="asker"/>.</summary>
    public bool TakenByOther(AiRequest kind, object asker, AiController bot, float now)
    {
        foreach (Entry e in _entries)
            if (e.Kind == kind && ReferenceEquals(e.About, asker) && e.Helper is { Pawn: { Health: > 0, bLyingOnGround: false } } helper &&
                !ReferenceEquals(helper, bot) && now - e.HelperSince is >= 0f and < AiRequestK.AskedSeconds) return true;
        return false;
    }
}

/// <summary>The lines. {0} is the place with its preposition ("near Vault chamber"), {1} the objective's name.</summary>
internal static class AiLines
{
    private static readonly string[] Down = ["I'm down {0}. Get me up!", "Knocked out {0}. Wake me!", "I'm out cold {0}. Help me up."];
    private static readonly string[] Grabbed = ["He's got me {0}!", "A spy has me {0}! Help!"];
    private static readonly string[] Fire = ["Under fire {0}, I need help.", "Taking hits {0}, I need help.", "Need backup {0}!"];
    private static readonly string[] FireSpy = ["Merc on me {0}! Help!", "A merc has me pinned {0}. Help!"];
    private static readonly string[] FireMerc = ["Spy on me {0}! Backup!", "This spy is too much for me {0}. Backup!"];
    private static readonly string[] Objective = ["They're at {1} and I can't get there.", "Someone take {1}, I'm tied up.", "Spies at {1}! I'm too far off."];
    private static readonly string[] Guarded = ["Merc guarding {1}. Draw him off?", "Can't get at {1}, there's a merc on it.", "{1} is guarded. Can you distract him?"];
    private static readonly string[] Heal = ["I'm hurt {0}. Can you heal me?", "Need healing {0}.", "Low on health {0}, heal me?"];
    private static readonly string[] Refill = ["I'm out of gear. Can I refill from your pack?", "Hold still a moment, I need a refill.", "You carry my spares. Coming for a refill."];
    private static readonly string[] Boost = ["Need a boost {0}.", "Boost me up {0}?", "Two-man climb {0}. Give me a hand?"];
    private static readonly string[] BoostFor = ["Need a boost to get to {1}.", "Boost me up to {1}?", "{1} takes two of us. Come and boost me?"];
    private static readonly string[] Hoist = ["Climb up over me.", "I'm hanging on, climb over me."];
    private static readonly string[] Lift = ["Climb on, I'll boost you.", "Up you go, climb on."];
    private static readonly string[] Going = ["Going for {1}.", "I'll take {1}.", "Heading for {1}."];
    private static readonly string[] Planting = ["Planting at {1}.", "Going to plant at {1}."];
    private static readonly string[] Carrying = ["I have the disk.", "Got the disk, taking it out."];
    private static readonly string[] Alarm = ["On my way to {1}.", "I've got {1}.", "Checking {1}."];
    private static readonly string[] Bomb = ["I'm on the bomb at {1}.", "Going for the bomb at {1}."];
    private static readonly string[] Answer = ["On my way.", "Coming.", "Hold on, I'm coming."];
    private static readonly string[] Divert = ["I'll draw him off.", "I'll distract him."];
    private static readonly string[] Thanks = ["Thanks!", "Thanks, mate.", "Cheers!", "Good job, thanks."];

    public static string[] For(AiRequest kind, bool spy, bool named) => kind switch
    {
        AiRequest.Down => Down,
        AiRequest.Grabbed => Grabbed,
        AiRequest.Fire => Fire,
        AiRequest.Objective => Objective,
        AiRequest.Guarded => Guarded,
        AiRequest.Heal => Heal,
        AiRequest.Refill => Refill,
        AiRequest.Boost => named ? BoostFor : Boost,
        AiRequest.Hoist => Hoist,
        AiRequest.Lift => Lift,
        AiRequest.Going => Going,
        AiRequest.Answer => Answer,
        _ => Thanks,
    };

    public static string[] ForGoing(SBase.SObjectiveTrigger objective, bool spy, bool carrying) => objective switch
    {
        _ when carrying => Carrying,
        SBase.SBombTargetObjectiveTrigger => spy ? Planting : Bomb,
        _ => spy ? Going : Alarm,
    };

    public static string[] ForDiversion => Divert;

    /// <summary>He sees who is on him.</summary>
    public static string[] ForFight(bool spy) => spy ? FireSpy : FireMerc;

    /// <summary>The line with its words in place. A place that has no name leaves no gap behind.</summary>
    public static string Fill(string line, string? place, string? name)
    {
        line = place is null ? line.Replace(" {0}", string.Empty, StringComparison.Ordinal) : line.Replace("{0}", place, StringComparison.Ordinal);
        line = line.Replace("{1}", name ?? "the objective", StringComparison.Ordinal);
        return char.IsLower(line[0]) ? char.ToUpperInvariant(line[0]) + line[1..] : line;
    }
}
