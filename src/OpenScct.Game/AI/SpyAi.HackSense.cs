using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>
/// Decides during a hack whether to finish it, leave, or ambush the merc nearby. Progress is kept, so leaving in time
/// is worth it.
/// </summary>
public sealed partial class SpyAi
{
    private Actor? _leftTerminal;
    private float _awayUntil = -100f;
    private float _leftAt = -100f;
    private bool _ambush;
    private float _hackJudgement = 1f;
    private Pawn? _hackThreat;

    /// <summary>Seconds of hacking a terminal still needs. Players see its percentage on the HUD.</summary>
    internal static float HackSecondsLeft(SComputerObjectiveTrigger terminal) =>
        SvmMath.Max(0f, terminal.CaptureTime - (terminal.bTriggering ? terminal.DeltaCaptureTime : 0f));

    /// <summary>The finished share of a terminal's hack, 0 to 1.</summary>
    internal static float HackDone(SComputerObjectiveTrigger terminal) => terminal.DominationCaptureTime > 0
        ? SvmMath.Clamp(1f - (HackSecondsLeft(terminal) / terminal.DominationCaptureTime), 0f, 1f) : 0f;

    /// <summary>True when the hack should go on: it ends before a merc can stop it, or no merc is near.</summary>
    private bool GoOnHacking(SComputerObjectiveTrigger terminal, float now, bool hurt)
    {
        // The few steps to the use spot cannot be broken off.
        if (!terminal.bTriggering) return true;
        float left = HackSecondsLeft(terminal);
        if (HackingRemotely) left /= SvmMath.Max(0.25f, Objectives.RemoteHacking.SpeedTo(Pawn, terminal)) * terminal.RemoteRate;
        bool aware;
        if (KnowsMercs && Mercs.Count > 0)
        {
            if (StaysAtHack(terminal, left, now, hurt, out aware)) return true;
            return LeaveHack(terminal, aware, now);
        }

        float danger = SecondsToStop(now, hurt, out _hackThreat, out aware) * _hackJudgement;
        if (left <= danger) return true;
        if (!aware && danger > ((SpyAiK.LeaveHackSeconds + (SpyAiK.LeaveHackEarlier * Difficulty.Stealth)) * (1f - (0.4f * Nerve))) + (Plays.Bluffs(Bot) ? 1.5f : 0f)) return true;
        return LeaveHack(terminal, aware, now);
    }

    private bool LeaveHack(SComputerObjectiveTrigger terminal, bool aware, float now)
    {
        _leftTerminal = terminal;
        _leftAt = now;
        _hack = HackPhase.Walk;
        _awayUntil = now + (aware ? SpyAiK.AwayHuntedSeconds : SpyAiK.AwaySeconds) * Traits.Factor(AiTrait.Patience);
        // The merc does not know where the spy is. Wait near the terminal for the merc to turn around instead of
        // running far.
        _ambush = !aware && Pawn.Health > SpyAiK.AmbushHealth && Bot.Random.FRand() < Difficulty.MeleeUse * Bot.Personality.Aggression;
        ForgetHideSpot();
        return false;
    }

    /// <summary>Seconds until a known merc could stop the hack, by shooting or after walking here.</summary>
    private float SecondsToStop(float now, bool hurt, out Pawn? who, out bool aware)
    {
        float health = SvmMath.Clamp(Pawn.Health / 100f, 0f, 1f);
        float kill = (SpyAiK.KillSeconds + (SpyAiK.KillHealthSeconds * health)) * (World.Match.LastObjective ? 1.25f : 1f);
        // A calm spy trusts more in finishing under fire.
        if (hurt) kill *= 1f + (.6f * Traits.Lean(AiTrait.Composure));
        who = null;
        // Hit by somebody unseen.
        aware = hurt;
        float best = hurt ? kill : float.MaxValue;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            float out_ = DisabledFor(c.Pawn, now);
            if (c.Confidence < 0.35f || out_ > SpyAiK.DownSeconds * 0.9f) continue;
            FVector to = c.Position - Pawn.Location;
            float d = to.Size();
            // A merc sensed a while ago may just as well have gone elsewhere. One last seen facing away is not urgent.
            bool turned = c.Pose is { } pose && now - c.PoseTime < SpyAiK.ComingSeconds &&
                ((Pawn.Location - pose.Position).SafeNormal() | pose.Rotation.Vector()) < 0.3f;
            if (now - c.Time > SpyAiK.ComingSeconds || turned && d > SpyAiK.ShootRange) continue;
            bool line = World.LineOpen(c.BelievedEye, AiSight.BodyCenter(Pawn));
            bool sees = c.Visible && c.Confirmed && line && d < SpyAiK.SeenHackingRange && Faces(c.Pawn, Pawn.Location, 0.6f) &&
                (!SuitHidesFrom(c.BelievedEye) || WatchedInEmf()) && out_ <= 0f && (hurt || d < SpyAiK.TouchNotice || World.LightOn(Pawn, AiSight.Eye(c.Pawn)) > SpyAiK.DimLight);
            float t;
            if (sees)
            {
                t = kill * (1f + (d / 2500f));
            }
            else
            {
                float way = (d * (line ? 1f : 1.35f)) + (MathF.Abs(to.Z) * 1.5f);
                t = out_ + (SvmMath.Max(0f, way - SpyAiK.ShootRange) / SpyAiK.MercPace) + (kill * 0.6f) + (turned ? SpyAiK.TurnSeconds : 0f);
                // The suit hides the spy from a merc who only comes to look.
                if (Cloaked) t += SvmMath.Min(CloakSecondsLeft, 5f);
            }

            if (t >= best && !(sees && !aware)) continue;
            best = SvmMath.Min(best, t);
            who = c.Pawn;
            aware |= sees;
        }

        return best;
    }

    /// <summary>True while the spy stays away from a hack left in time, because the merc is still about it.</summary>
    private bool KeepsAway(float now) => now < _awayUntil && _leftTerminal is { } left &&
        (now - _leftAt < SpyAiK.AwayLeastSeconds || MercBelievedAt(left.Location, SpyAiK.AwayRange));

    /// <summary>What the finished share of a hack is worth on the way to a terminal (uu).</summary>
    private static float ProgressWorth(SComputerObjectiveTrigger terminal) => HackDone(terminal) * SpyAiK.ProgressWorth;
}
