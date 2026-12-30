using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>
/// A hack under way against a merc on his way: finish it, leave in time, or leave and wait for him nearby. What was
/// hacked is kept, so a terminal left in time is worth coming back to.
/// </summary>
public sealed partial class SpyAi
{
    private Actor? _leftTerminal;
    private float _awayUntil = -100f;
    private float _leftAt = -100f;
    private bool _ambush;
    private float _hackJudgement = 1f;
    private Pawn? _hackThreat;

    /// <summary>Hacks this spy broke off himself, and hacks he went on with under fire.</summary>
    public int HacksLeft { get; private set; }

    /// <summary>The seconds of hacking a terminal still takes, as its percent on the HUD tells everyone.</summary>
    internal static float HackSecondsLeft(SComputerObjectiveTrigger terminal) =>
        SvmMath.Max(0f, terminal.CaptureTime - (terminal.bTriggering ? terminal.DeltaCaptureTime : 0f));

    /// <summary>The part of a terminal's hack that is done, 0 to 1.</summary>
    internal static float HackDone(SComputerObjectiveTrigger terminal) => terminal.DominationCaptureTime > 0
        ? SvmMath.Clamp(1f - (HackSecondsLeft(terminal) / terminal.DominationCaptureTime), 0f, 1f) : 0f;

    /// <summary>
    /// Whether the hack under way goes on: yes when it ends before a merc can stop it, and while none is near. With a
    /// merc on him for longer than he would live, or one about to walk in, the spy leaves.
    /// </summary>
    private bool GoOnHacking(SComputerObjectiveTrigger terminal, float now, bool hurt)
    {
        // The few steps to the use spot cannot be broken off.
        if (!terminal.bTriggering) return true;
        float left = HackSecondsLeft(terminal);
        if (HackingRemotely) left /= SvmMath.Max(0.25f, Objectives.RemoteHacking.SpeedTo(Pawn, terminal)) * terminal.RemoteRate;
        float danger = SecondsToStop(now, hurt, out _hackThreat, out bool aware) * _hackJudgement;
        if (left <= danger) return true;
        if (!aware && danger > ((SpyAiK.LeaveHackSeconds + (SpyAiK.LeaveHackEarlier * Difficulty.Stealth)) * (1f - (0.4f * Nerve))) + (Plays.Bluffs(Bot) ? 1.5f : 0f)) return true;

        HacksLeft++;
        _leftTerminal = terminal;
        _leftAt = now;
        _hack = HackPhase.Walk;
        _awayUntil = now + (aware ? SpyAiK.AwayHuntedSeconds : SpyAiK.AwaySeconds) * Traits.Factor(AiTrait.Patience);
        // He does not know where the spy is: wait for his back near the terminal instead of running far.
        _ambush = !aware && Pawn.Health > SpyAiK.AmbushHealth && Bot.Random.FRand() < Difficulty.MeleeUse * Bot.Personality.Aggression;
        ForgetHideSpot();
        return false;
    }

    /// <summary>
    /// The seconds until a merc this spy knows of could stop him. A merc who has him in sight needs the time it takes to
    /// shoot him down; one who has not needs the way here first.
    /// </summary>
    private float SecondsToStop(float now, bool hurt, out Pawn? who, out bool aware)
    {
        float health = SvmMath.Clamp(Pawn.Health / 100f, 0f, 1f);
        float kill = (SpyAiK.KillSeconds + (SpyAiK.KillHealthSeconds * health)) * (World.Match.LastObjective ? 1.25f : 1f);
        // One who keeps his head under fire trusts himself to finish.
        if (hurt) kill *= 1f + (.6f * Traits.Lean(AiTrait.Composure));
        who = null;
        // Hit by someone he does not see.
        aware = hurt;
        float best = hurt ? kill : float.MaxValue;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            float out_ = DisabledFor(c.Pawn, now);
            if (c.Confidence < 0.35f || out_ > SpyAiK.DownSeconds * 0.9f) continue;
            FVector to = c.Position - Pawn.Location;
            float d = to.Size();
            // One heard or seen a while ago went elsewhere as likely as here. One last seen with his back to the spy is no hurry.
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
                // The suit hides him from a merc who only comes to look.
                if (Cloaked) t += SvmMath.Min(CloakSecondsLeft, 5f);
            }

            if (t >= best && !(sees && !aware)) continue;
            best = SvmMath.Min(best, t);
            who = c.Pawn;
            aware |= sees;
        }

        return best;
    }

    /// <summary>The spy left a hack in time and the merc is still about it: not back yet.</summary>
    private bool KeepsAway(float now) => now < _awayUntil && _leftTerminal is { } left &&
        (now - _leftAt < SpyAiK.AwayLeastSeconds || MercBelievedAt(left.Location, SpyAiK.AwayRange));

    /// <summary>What the hacked part of a terminal is worth on the way to it (uu).</summary>
    private static float ProgressWorth(SComputerObjectiveTrigger terminal) => HackDone(terminal) * SpyAiK.ProgressWorth;
}
