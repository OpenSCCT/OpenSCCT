using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>
/// Presses a plain switch in reach as a player does: look at it, hold Use until the menu opens, move the selection to
/// the switch with S, let go and keep off the keys while the hand is out.
/// </summary>
public sealed class SwitchPress(AiController bot)
{
    private const float FaceSeconds = 3f, OpenSeconds = 1f, MenuSeconds = 3f, UseSeconds = 4f;

    private enum Phase : byte
    {
        Face,
        Press,
        Menu,
        Use,
    }

    private static readonly Name NameMenu = new("s_MenuInteraction");
    private SInterrupteur? _button;
    private Phase _phase;
    private float _phaseAt;
    private bool _downHeld;

    public void Begin(SInterrupteur button, float now)
    {
        _button = button;
        Enter(Phase.Face, now);
    }

    /// <summary>One tick: null while it goes on, true once the switch is pressed, false when it does not take the press.</summary>
    public bool? Tick(float now, ref AiPlan plan)
    {
        if (_button?.TriggerInteraction is not { } entry || bot.Pawn is not { } pawn) return false;
        SPlayerController pc = bot.Controller;
        float t = now - _phaseAt;
        plan.Keys = default;
        plan.Crouched = null;
        if (_phase is Phase.Face or Phase.Press)
        {
            FRotator r = (_button.Location - AiSight.Eye(pawn)).Rotation();
            plan.Yaw = r.Yaw & 0xFFFF;
            plan.Pitch = r.Pitch;
            plan.Tolerance = 65536;
        }

        switch (_phase)
        {
            case Phase.Face:
                if (!entry.bUsable || t > FaceSeconds) return false;
                if (!Listed(pc, entry))
                {
                    // Not in its reach yet, or a spy's body still turned away: a slow step toward it.
                    if (t > 0.6f && NavFollower.Horizontal(entry.Location - pawn.Location) > pawn.CollisionRadius + 14f)
                    {
                        plan.Keys.BT_Up = 1;
                        plan.Keys.FastSpeed = false;
                    }
                }
                else if (t > 0.2f && NavFollower.Horizontal(pawn.Velocity) < 5f && Walking(pc) &&
                    NavFollower.YawError(pc.Rotation.Yaw & 0xFFFF, plan.Yaw ?? 0) < 1500)
                {
                    plan.Keys.bUsing = 1;
                    Enter(Phase.Press, now);
                }

                return null;

            case Phase.Press:
                if (t > OpenSeconds) return false;
                plan.Keys.bUsing = 1;
                if (pc.IsInState(NameMenu))
                {
                    _downHeld = false;
                    Enter(Phase.Menu, now);
                }

                return null;

            case Phase.Menu:
                plan.Yaw = null;
                if (!pc.IsInState(NameMenu))
                {
                    Enter(Phase.Use, now);
                    return null;
                }

                if (t > MenuSeconds) return false;
                if (ReferenceEquals(pc.IManager?.GetCurrentInteraction(), entry))
                {
                    Enter(Phase.Use, now);
                    return null;
                }

                plan.Keys.bUsing = 1;
                _downHeld = !_downHeld;
                plan.Keys.BT_Down = _downHeld ? (byte)1 : (byte)0;
                return null;

            default:
                plan.Yaw = null;
                return t > 0.2f && Walking(pc) || t > UseSeconds ? true : null;
        }
    }

    private void Enter(Phase phase, float now)
    {
        _phase = phase;
        _phaseAt = now;
    }

    private static bool Walking(SPlayerController pc) => pc.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal);

    private static bool Listed(SPlayerController pc, SInteractObject entry) =>
        pc.IManager is { } manager && Array.IndexOf(manager.Interactions, entry) >= 0 && entry.CanUse(pc);
}
