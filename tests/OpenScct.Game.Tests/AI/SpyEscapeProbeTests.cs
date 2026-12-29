using System;
using System.Globalization;
using System.IO;
using System.Text;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Net;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Measures what a spy does from the first hit of a merc on his feet in the open (SVM_ESCAPE names the report file).</summary>
[Collection(AiMatchCollection.Name)]
public sealed class SpyEscapeProbeTests
{
    [Theory]
    [InlineData("AquaD")]
    [InlineData("MuseD")]
    public void Measure(string map)
    {
        string? report = Environment.GetEnvironmentVariable("SVM_ESCAPE");
        Assert.SkipWhen(string.IsNullOrEmpty(report), "A measurement: SVM_ESCAPE names the report file.");
        AiSkill skill = AiDifficulty.TryParse(Environment.GetEnvironmentVariable("SVM_ESCAPE_SKILL"), out AiSkill s0) ? s0 : AiSkill.Expert;
        int runs = int.TryParse(Environment.GetEnvironmentVariable("SVM_ESCAPE_RUNS"), out int r) ? r : 24;
        int first = int.TryParse(Environment.GetEnvironmentVariable("SVM_ESCAPE_FIRST"), out int f) ? f : 1;
        var text = new StringBuilder();
        for (int seed = first; seed < first + runs; seed++)
        {
            using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(skill), seed: (ulong)seed, map: map);
            s.Merc.Difficulty = AiDifficulty.For(AiSkill.Expert);
            if (!s.Pair(600f, 1300f, seed)) { text.AppendLine(CultureInfo.InvariantCulture, $"{map} {seed} no place"); continue; }
            // What the spy swept before he was put here is out of date by then.
            s.Step(1.6f);
            s.Seen();
            s.Release(s.Merc, s.Spy);
            float firstHit = -1f, broke = -1f, still = 0f, crouched = 0f, seen = 0f, objective = 0f, died = -1f, breakRun = 0f;
            int full = s.Spy.Pawn!.Health, low = full;
            float start = s.Now; string last = ""; float lineLast = 0f; int rolls = 0;
            var trace = new StringBuilder();
            float dt = 1f / Sim.Hz;
            s.Step(20f, () =>
            {
                if (died >= 0f) return;
                if (s.Spy.Controller.Pawn is not OpenScct.Game.SBase.SBasePawn spy || spy.Health <= 0) { died = s.Now; return; }
                low = Math.Min(low, spy.Health);
                if (firstHit < 0f && spy.Health < full) firstHit = s.Now;
                if (s.Merc.Pawn is not { } merc) return;
                bool line = s.World.LineOpen(AiSight.Eye(merc), AiSight.BodyCenter(spy));
                var brain = s.Spy.Brain as SpyAi;
                if (brain is null) return;
                rolls = brain.Rolls;
                float speed = NavFollower.Horizontal(spy.Velocity);
                if (firstHit >= 0f)
                {
                    if (line)
                    {
                        seen += dt; breakRun = 0f;
                        if (speed < 60f && spy.Physics == EPhysics.PHYS_Walking) still += dt;
                        if (spy.bIsCrouched) crouched += dt;
                        if (brain.Goal is SpyAi.GHack or SpyAi.GObjective) objective += dt;
                    }
                    else { breakRun += dt; if (broke < 0f && breakRun > 0.5f) broke = s.Now - firstHit; }
                }
                string now = $"{SpyAi.GoalName(brain.Goal)}/{s.Spy.Gadgets.Active} line={(line ? 1 : 0)} crouch={(spy.bIsCrouched ? 1 : 0)} {spy.Controller?.GetStateName()}";
                if (now != last || s.Now - lineLast >= 0.5f)
                {
                    lineLast = s.Now; last = now;
                    trace.AppendLine(CultureInfo.InvariantCulture, $"   {s.Now - start,6:F2} hp={spy.Health,3} v={speed,4:F0} d={(merc.Location - spy.Location).Size(),5:F0} {now} way={brain.Follower.NextIndex}/{brain.Follower.Path.Count} hide={brain.HideSpot} at={spy.Location} merc={s.Merc.Brain!.Status[..Math.Min(18, s.Merc.Brain.Status.Length)]}");
                }
            });
            text.AppendLine(CultureInfo.InvariantCulture, $"RUN {map} {seed} hit={(firstHit < 0f ? -1f : firstHit - start):F2} died={(died < 0f ? -1f : died - Math.Max(firstHit, start)):F2} low={low} broke={broke:F2} seen={seen:F2} still={still:F2} crouched={crouched:F2} objective={objective:F2} rolls={rolls}");
            text.Append(trace);
            foreach (var e in s.Spy.Events.Since(0)) text.AppendLine("   EV " + e);
        }

        File.WriteAllText(report + "." + map + ".txt", text.ToString());
    }
}
