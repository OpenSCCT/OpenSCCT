using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

// Whether, how far and how soon a bot helps (docs/AI.md, "Helping team mates"). Teamwork here includes the personality.
public sealed partial class TeamAi
{
    private TeamGoal _needGoal;
    private SBasePawn? _needFor;
    private float _needSince;

    /// <summary>How far the bot goes for a teammate (uu).</summary>
    private float HelpRange => TeamAiK.HelpRange * (0.4f + 0.6f * SvmMath.Min(1.25f, _bot.Teamwork));

    /// <summary>Share of a teammate's health below which the bot walks over to heal.</summary>
    private float HealBelow => 0.5f + 0.35f * SvmMath.Min(1f, _bot.Teamwork);

    /// <summary>How long a need must exist before the bot leaves its own work for it (s).</summary>
    private float HelpDelay => TeamAiK.HelpDelaySeconds * SvmMath.Max(0f, 1f - _bot.Teamwork);

    /// <summary>What a help is worth to the bot, on the scale of <see cref="Work"/>.</summary>
    private float Will(float score, float distance) =>
        score * (0.35f + 0.65f * _bot.Teamwork) * (1f - (0.25f * SvmMath.Min(1f, distance / TeamAiK.HelpRange)));

    /// <summary>What the bot's own work is worth now. A help must be worth more.</summary>
    private float Work(SBasePawn pawn) => _bot.Brain switch
    {
        MercAi { Goal: MercAi.GEngage or MercAi.GFinish or MercAi.GFrag or MercAi.GDefuse or MercAi.GRespond } => 1f,
        MercAi { Goal: MercAi.GInvestigate or MercAi.GAlarm } => 0.5f,
        MercAi { Goal: MercAi.GErrand } => 0.3f,
        MercAi => 0.2f,
        SpyAi { Goal: SpyAi.GEvade or SpyAi.GHide or SpyAi.GGrab or SpyAi.GDrop } => 0.8f,
        SpyAi when pawn.CarriedFlag is not null => 0.6f,
        SpyAi { Goal: SpyAi.GHack or SpyAi.GObjective } => 0.3f,
        _ => 0.15f,
    };

    /// <summary>True for work that no wound can wait for: an alarm, a charge, a hack or an attack.</summary>
    private bool WorkFirst(SBasePawn pawn, float now)
    {
        if (pawn is SPAWNDEFENSE) return _bot.World.NeededForAlarm(_bot, now) || _bot.World.NeededForBomb(_bot);
        return _bot.Brain is SpyAi { AtTerminal: true } or SpyAi { InMelee: true } or SpyAi { Goal: SpyAi.GShock };
    }

    /// <summary>True when the need the bot would act on has existed for <see cref="HelpDelay"/>.</summary>
    private bool Noticed(TeamGoal goal, SBasePawn? mate, float now)
    {
        if (goal != _needGoal || !ReferenceEquals(mate, _needFor))
        {
            _needGoal = goal;
            _needFor = mate;
            _needSince = now;
        }

        // Somebody who waits for the bot (a boost, a hoist) has already asked.
        return goal is TeamGoal.ClimbBoost or TeamGoal.ClimbHoist or TeamGoal.OfferBoost || mate is not null && CalledFor(mate, now) || now - _needSince >= HelpDelay;
    }

    /// <summary>Drops the current goal without counting it as given up.</summary>
    private void CallOff()
    {
        Goal = TeamGoal.None;
        _target = null;
        _stuckSince = -1f;
        _follower?.Clear();
        _doors?.Reset();
    }

    // ---- the way there --------------------------------------------------------------------------------------------

    private DoorAi? _doors;
    private float _plannedAt = -10f;
    private int _planWaits;

    /// <summary>The follower for team goals, with its own door handling.</summary>
    private NavFollower Follow(NavFollower route, bool spy)
    {
        _doors = new DoorAi(_bot, route, spy);
        return _follower = route;
    }

    private float _pressedOnSince = -1f;
    private float _stepBackUntil = -100f;

    /// <summary>Backs off when the teammate's body blocks the way around. True while it does.</summary>
    private bool StepBackFrom(SBasePawn pawn, SBasePawn mate, float d, float now, ref AiPlan plan)
    {
        if (now >= _stepBackUntil)
        {
            bool stopped = d < TeamAiK.MenuBackOff - 25f && pawn.Velocity.SizeSquared() < TeamAiK.MenuStillSpeed * TeamAiK.MenuStillSpeed;
            if (!stopped || _pressedOnSince < 0f || now < _pressedOnSince)
            {
                _pressedOnSince = stopped ? now : -1f;
                return false;
            }

            if (now - _pressedOnSince < TeamAiK.PressOnSeconds || !GroundBehind(pawn, mate)) return false;
            _pressedOnSince = -1f;
            _stepBackUntil = now + TeamAiK.StepBackSeconds;
        }

        if (d > TeamAiK.MenuBackOff + 25f || !GroundBehind(pawn, mate))
        {
            _stepBackUntil = now;
            return false;
        }

        LookAt(pawn, mate.Location, ref plan);
        plan.Keys = default;
        plan.Keys.BT_Down = 1;
        return true;
    }

    private float _heldUpSince = -1f;
    private float _noRoomUntil = -100f;

    /// <summary>True when a wall stops the backing off. The bot then turns another way for a while.</summary>
    private bool NoRoomBehind(SBasePawn pawn, float now)
    {
        if (pawn.Velocity.SizeSquared() > 20f * 20f || _heldUpSince < 0f || now - _heldUpSince > 1f)
        {
            _heldUpSince = now;
            return false;
        }

        if (now - _heldUpSince < 0.4f) return false;
        _heldUpSince = -1f;
        _noRoomUntil = now + 1.5f;
        return true;
    }

    /// <summary>Extra way cost for a spy's walks: believed mercs, flares, sensors and mines.</summary>
    private Func<int, float>? Danger()
    {
        if (_bot.Brain is not SpyAi spy) return null;
        Func<int, float>? mercs = spy.DangerPenalty(_bot.Difficulty.Stealth);
        NavGraph graph = _follower!.Graph;
        return n => (mercs?.Invoke(n) ?? 0f) + spy.Security.Penalty(_bot, graph.Node(n).Floor);
    }

    /// <summary>True when a spy should crouch: in the dark with a merc believed near.</summary>
    private bool Sneaks(SBasePawn pawn, float now)
    {
        if (pawn is not SPawnAttaque || now - _bot.HurtAt < 2f || _bot.World.LightAround(NavFollower.Feet(pawn)) >= EvasionK.LitLevel) return false;
        foreach (AiContact c in _bot.Memory.Contacts)
            if (c.Confidence > 0.25f && (c.Position - pawn.Location).SizeSquared() < TeamAiK.SneakRange * TeamAiK.SneakRange) return true;
        return false;
    }
}
