using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using EK = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.AI;

/// <summary>Radar marks and noise makers: what gadgets tell a bot, or make it believe.</summary>
public sealed partial class AiController
{
    /// <summary>When this merc next hears each snare. Never again once they have seen what it is.</summary>
    private readonly Dictionary<SNoiseEmitter, float> _snareNext = new();

    /// <summary>Shows marked enemies on the radar: spy bullets for spies, trap mines and lasers for mercs.</summary>
    private void ReadMarks(float now)
    {
        int side = _pawn is SPawnAttaque ? EK.SpyBulletTeam : 1;
        foreach (Pawn enemy in Enemies)
        {
            if (enemy is SBasePawn { bSpyBulletOn: true } marked && marked.iTeamSpying == side)
                Memory.Report(marked, marked.Location, now, SpyGadgetK.SensorConfidence, AiContactSource.Sensed);
        }
    }

    /// <summary>A snare sounds like a spy on foot until the merc is close enough to see it.</summary>
    private void HearSnares(FVector eye, float now)
    {
        IReadOnlyList<SNoiseEmitter> snares = World.Snares;
        if (snares.Count == 0)
        {
            if (_snareNext.Count > 0) _snareNext.Clear();
            return;
        }

        for (int i = 0; i < snares.Count; i++)
        {
            SNoiseEmitter snare = snares[i];
            if (_snareNext.TryGetValue(snare, out float next) && now < next || SnareSpy(snare) is not { } who) continue;
            FVector to = snare.Location - eye;
            float distance = to.Size();
            if (distance < AiK.SnareSeenRange && (to | Controller.Rotation.Vector()) > distance * 0.3f &&
                World.LineOpen(eye, snare.Location + snare.Rotation.Vector() * 8f))
            {
                _snareNext[snare] = float.MaxValue;
                if (Memory.Find(who) is { Visible: false, Source: AiContactSource.Heard } fooled) fooled.Confidence = 0.02f;
                continue;
            }

            _snareNext[snare] = now + Random.RandRange(1f, 2.5f);
            if (Memory.Find(who) is { Source: AiContactSource.Seen } seen && now - seen.Time < 3f) continue;
            float heard = AiNoiseBoard.Heard(World, new AiNoise(snare.Location, EK.SnareFootstepRadius, 1f, snare, who, false, now), eye, Difficulty);
            if (heard <= 0f) continue;
            float blur = distance * AiK.HearingBlur;
            FVector guess = snare.Location + new FVector(Random.RandRange(-blur, blur), Random.RandRange(-blur, blur), 0f);
            Memory.Report(who, guess, now, SvmMath.Clamp(0.35f + 0.5f * heard, 0f, 0.85f), AiContactSource.Heard);
        }
    }

    /// <summary>The spy a snare passes for: its owner, or another spy when the owner is dead.</summary>
    private Pawn? SnareSpy(SNoiseEmitter snare)
    {
        if (snare.Owner is { Pawn: { } own } && !AiMemory.IsDead(own)) return own;
        foreach (Pawn enemy in Enemies)
        {
            if (enemy is SPawnAttaque) return enemy;
        }

        return null;
    }
}
