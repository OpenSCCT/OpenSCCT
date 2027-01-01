using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

// Whether, how far and how soon a bot helps a mate (docs/AI.md, "Helping team mates"). Teamwork here is the
// difficulty's knob times the personality's (AiController.Teamwork): about 0.1 for an Easy bot, 1 for an Expert one,
// a third more for the Support style.
public sealed partial class TeamAi
{
    private TeamGoal _needGoal;
    private SBasePawn? _needFor;
    private float _needSince;

    /// <summary>How far he goes for a mate (uu).</summary>
    private float HelpRange => TeamAiK.HelpRange * (0.4f + 0.6f * SvmMath.Min(1.25f, _bot.Teamwork));

    /// <summary>The share of his health under which a mate is worth a walk.</summary>
    private float HealBelow => 0.5f + 0.35f * SvmMath.Min(1f, _bot.Teamwork);

    /// <summary>A need stands this long before he leaves what he does for it (s).</summary>
    private float HelpDelay => TeamAiK.HelpDelaySeconds * SvmMath.Max(0f, 1f - _bot.Teamwork);

    /// <summary>What a help of <paramref name="score"/> is worth to him, on the scale of <see cref="Work"/>.</summary>
    private float Will(float score, float distance) =>
        score * (0.35f + 0.65f * _bot.Teamwork) * (1f - (0.25f * SvmMath.Min(1f, distance / TeamAiK.HelpRange)));

    /// <summary>What his own business is worth now: a help must be worth more to him.</summary>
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

    /// <summary>
    /// The round needs him where no mate's wound can wait for: a terminal under attack or a planted charge that is his to
    /// see to, a hack he has begun, a spy in his hands. A mate lying beside him is picked up all the same by a merc, unless it is a charge.
    /// </summary>
    private bool WorkFirst(SBasePawn pawn, float now)
    {
        if (pawn is SPAWNDEFENSE) return _bot.World.NeededForAlarm(_bot, now) || _bot.World.NeededForBomb(_bot);
        return _bot.Brain is SpyAi { AtTerminal: true } or SpyAi { InMelee: true } or SpyAi { Goal: SpyAi.GShock };
    }

    /// <summary>True once the need he would act on has stood for <see cref="HelpDelay"/>.</summary>
    private bool Noticed(TeamGoal goal, SBasePawn? mate, float now)
    {
        if (goal != _needGoal || !ReferenceEquals(mate, _needFor))
        {
            _needGoal = goal;
            _needFor = mate;
            _needSince = now;
        }

        // Someone who waits for him (a boost, a hoist) has asked already.
        return goal is TeamGoal.ClimbBoost or TeamGoal.ClimbHoist or TeamGoal.OfferBoost || mate is not null && CalledFor(mate, now) || now - _needSince >= HelpDelay;
    }

    /// <summary>Drops the goal under way without counting it as given up.</summary>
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

    /// <summary>The follower of the team goals' walks, with its own handling of closed doors.</summary>
    private NavFollower Follow(NavFollower route, bool spy)
    {
        _doors = new DoorAi(_bot, route, spy);
        return _follower = route;
    }

    private float _pressedOnSince = -1f;
    private float _stepBackUntil = -100f;

    /// <summary>
    /// The mate himself stands in the way round him, in a corner or a doorway: a few steps back give him the room to turn
    /// to the bot, and both see each other's face. True while it backs off.
    /// </summary>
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

    /// <summary>Backing off gets him nowhere (a wall behind him): for a while he turns another way.</summary>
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

    /// <summary>What a spy's own walks keep away from: believed mercs, flares, sensors and mines.</summary>
    private Func<int, float>? Danger()
    {
        if (_bot.Brain is not SpyAi spy) return null;
        Func<int, float>? mercs = spy.DangerPenalty(_bot.Difficulty.Stealth);
        NavGraph graph = _follower!.Graph;
        return n => (mercs?.Invoke(n) ?? 0f) + spy.Security.Penalty(_bot, graph.Node(n).Floor);
    }

    /// <summary>A spy goes low where it is dark and a merc is believed about, as on his own errands.</summary>
    private bool Sneaks(SBasePawn pawn, float now)
    {
        if (pawn is not SPawnAttaque || now - _bot.HurtAt < 2f || _bot.World.LightAround(NavFollower.Feet(pawn)) >= EvasionK.LitLevel) return false;
        foreach (AiContact c in _bot.Memory.Contacts)
            if (c.Confidence > 0.25f && (c.Position - pawn.Location).SizeSquared() < TeamAiK.SneakRange * TeamAiK.SneakRange) return true;
        return false;
    }
}
