using System;
using OpenScct.Core;
using OpenScct.Core.Engine;

namespace OpenScct.Game.AI;

public sealed partial class SpyAi
{
    private const float AttentionSeconds = 0.5f;
    private const float AttentionRepeatSeconds = 1.3f;
    private const float HeardAttentionRange = 1200f;
    private const float GlimpseAttentionRange = 1600f;

    private float _attentionUntil = -1f;
    private float _nextAttention = -1f;
    private FVector _attentionPoint;

    private void AttendToContacts(float now, ref AiPlan plan)
    {
        if (Goal is not (GIdle or GHack or GObjective) || AtTerminal || OpeningWay ||
            Bot.Gadgets.Active != SpyGadgetAct.None || Pawn.Physics != EPhysics.PHYS_Walking ||
            Follower.CurrentKind is not (null or NavEdgeKind.Walk or NavEdgeKind.Crouch) ||
            !CanGlance(plan.Keys))
        {
            _attentionUntil = -1f;
            return;
        }

        if (now >= _attentionUntil && now >= _nextAttention && AttentionContact(now) is { } contact)
        {
            // A quick look at the place we heard or glimpsed, using the remembered estimate rather than the live pawn.
            _attentionPoint = contact.Position;
            _attentionUntil = now + AttentionSeconds;
            _nextAttention = now + AttentionRepeatSeconds;
        }

        if (now < _attentionUntil)
        {
            LookAt(new FVector(_attentionPoint.X, _attentionPoint.Y, AiSight.Eye(Pawn).Z), ref plan);
        }
    }

    private int _roundLook;
    private float _roundLookAt = -1f;
    private int _backYaw;
    private float _backUntil = -1f;
    private float _nextBack = -1f;

    /// <summary>
    /// The camera turns freely while the hands are at a terminal or he sits in his hiding place: he swings it round,
    /// first to the last place a merc was seen or heard, then along the ways in. On a walk he looks behind now and then.
    /// </summary>
    private void WatchSurroundings(float now, ref AiPlan plan)
    {
        if (Difficulty.Stealth < 0.3f && Traits.Lean(AiTrait.Curiosity) <= 0f || now < _attentionUntil || Bot.Gadgets.Active != SpyGadgetAct.None || InMelee) return;
        bool atScreen = Goal == GHack && Pc.IsInState(NAME_s_Computer_Use);
        bool waits = !plan.Keys.Moving && Pawn.Physics == EPhysics.PHYS_Walking && Goal is GEvade or GHide;
        if (atScreen || waits)
        {
            if (waits && Bot.Memory.Best() is { Visible: true }) return;
            float dwell = 0.45f + 0.5f * (1f - Difficulty.Stealth);
            if (now - _roundLookAt > dwell || now < _roundLookAt)
            {
                _roundLookAt = now;
                FVector eye = AiSight.Eye(Pawn);
                for (int i = 0; i < 4; i++)
                {
                    _roundLook = (_roundLook + 1) & 3;
                    if (World.LineOpen(eye, eye + new FRotator(0, _roundLook * 16384 + 8192, 0).Vector() * 300f)) break;
                }
            }

            plan.Yaw = (_roundLook * 16384 + 8192) & 0xFFFF;
            plan.Pitch = 0;
            plan.Tolerance = 65536;
            return;
        }

        if (Goal is not (GHack or GObjective or GEvade) || AtTerminal || OpeningWay || Pawn.Physics != EPhysics.PHYS_Walking || Follower.ActiveLink >= 0 ||
            Follower.CurrentKind is not (null or NavEdgeKind.Walk) || !CanGlance(plan.Keys) || plan.Yaw is not int ahead || plan.MoveYaw is not null)
        {
            _backUntil = -1f;
            return;
        }

        if (now >= _nextBack && now >= _backUntil && plan.Keys.BT_Up != 0 && StraightAhead() > 260f && World.FloorAlong(Feet, ahead, 420f))
        {
            _backUntil = now + 0.5f;
            _nextBack = now + (Bot.Random.RandRange(2.5f, 4.5f) * LookBackFactor);
        }

        if (now >= _backUntil) return;
        _backYaw = (ahead + 32768) & 0xFFFF;
        plan.MoveYaw = ahead;
        plan.Yaw = _backYaw;
        plan.Tolerance = 65536;
    }

    /// <summary>
    /// The time between two looks behind, against the usual: a stealthy spy looks more often, and a curious one far more
    /// often than one who minds nothing.
    /// </summary>
    internal float LookBackFactor
    {
        get
        {
            float curious = Traits.Factor(AiTrait.Curiosity);
            return 1f / (SvmMath.Max(.3f, Difficulty.Stealth) * curious * curious);
        }
    }

    private static readonly Name NAME_s_Computer_Use = new("s_Computer_Use");

    private static bool CanGlance(AiInput keys) => (keys.bRoll | keys.bUsing | keys.bFire | keys.bAltFire | keys.bFireMode | keys.bUseBackToWall) == 0 &&
        keys.Command1 == AiCommand.None && keys.Command2 == AiCommand.None && (keys.BT_Up != 0 || !keys.Moving);

    private AiContact? AttentionContact(float now)
    {
        AiContact? best = null;
        float bestScore = 0f;
        foreach (AiContact contact in Bot.Memory.Contacts)
        {
            // A recognized threat already has a tactical response. Let it keep control of the view.
            if (contact.Visible && contact.Confirmed)
            {
                return null;
            }

            bool glimpse = contact.Visible && contact.Spot >= 0.1f;
            bool heard = !contact.Visible && contact.Source == AiContactSource.Heard && contact.Confidence >= 0.42f;
            if ((!glimpse && !heard) || now - contact.Time > AttentionSeconds)
            {
                continue;
            }

            FVector to = contact.Position - Pawn.Location;
            float range = glimpse ? GlimpseAttentionRange : HeardAttentionRange;
            float distance = NavFollower.Horizontal(to);
            if (distance >= range || MathF.Abs(to.Z) > 200f)
            {
                continue;
            }

            float score = glimpse ? 1f + contact.Spot : contact.Confidence * (1f - distance / range);
            if (score > bestScore)
            {
                best = contact;
                bestScore = score;
            }
        }

        return best;
    }
}
