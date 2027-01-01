using System;
using Godot;
using OpenScct.Core;
using OpenScct.Game.Equipment;
using OpenScct.Provenance;
using OpenScctGame.Render.Characters;

namespace OpenScctGame.Views;

/// <summary>
/// A weapon's view model channels (<see cref="ViewModelAnim"/>) as <see cref="ChannelPose"/>s. One-shots run over the
/// time the simulation gives them and are drawn between ticks (<see cref="OneShotClock"/>). Backward plays sample from
/// the end. Loops run at their LoopAnim rate. Only reads the simulation.
/// </summary>
public sealed class ViewModelPose
{
    [Provenance(ProvenanceKind.Decoded, "SWeaponFirst.ukx: the view model clips run at 15 fps (Equipment K clip data)")]
    public const float DefaultFps = 15f;

    private readonly ChannelPose[] _channels = new ChannelPose[ViewModelAnim.ChannelCount];
    private readonly Name[] _sequence = new Name[ViewModelAnim.ChannelCount];
    private readonly float[] _remaining = new float[ViewModelAnim.ChannelCount];
    private readonly float[] _duration = new float[ViewModelAnim.ChannelCount];
    private readonly float[] _loopTime = new float[ViewModelAnim.ChannelCount];
    private readonly Name[] _tickSequence = new Name[ViewModelAnim.ChannelCount];
    private readonly float[] _tickRemaining = new float[ViewModelAnim.ChannelCount];
    private readonly Name[] _prevSequence = new Name[ViewModelAnim.ChannelCount];
    private readonly float[] _prevRemaining = new float[ViewModelAnim.ChannelCount];
    private ViewModelAnim? _tickAnim;
    private int _samples;
    private float _landingBlendLeft;
    private const float LandingBlendSeconds = 0.1f;

    private static bool IsLanding(Name sequence) =>
        sequence == ViewModelClips.FirstLandStFd2 || sequence == ViewModelClips.FirstLandStHi2;

    /// <summary>After each client tick: the channels' sequences and time left, for the drawing between ticks.</summary>
    public void OnTick(ViewModelAnim? anim)
    {
        if (!ReferenceEquals(anim, _tickAnim))
        {
            _tickAnim = anim;
            _samples = 0;
            _landingBlendLeft = 0f;
            Array.Clear(_sequence);
        }

        if (anim is null)
        {
            return;
        }

        for (int c = 0; c < ViewModelAnim.ChannelCount; c++)
        {
            _prevSequence[c] = _tickSequence[c];
            _prevRemaining[c] = _tickRemaining[c];
            _tickSequence[c] = anim.Sequence(c);
            _tickRemaining[c] = anim.Remaining(c);
        }

        _samples++;
    }

    /// <summary>The time left of channel <paramref name="c"/> at the drawn moment, <paramref name="alpha"/> of the way into the tick.</summary>
    private float DrawnRemaining(ViewModelAnim anim, int c, float alpha)
    {
        Name sequence = anim.Sequence(c);
        float remaining = anim.Remaining(c);
        if (!ReferenceEquals(anim, _tickAnim) || _samples == 0 || _tickSequence[c] != sequence || _tickRemaining[c] != remaining)
        {
            // No sample of this state yet (the view model was just shown, or the simulation moved on without a sample).
            return remaining;
        }

        float full = anim.Data(c).Seconds(anim.Rate(c)) + anim.TweenTime(c);
        return OneShotClock.Remaining(_samples > 1, _prevSequence[c], _prevRemaining[c], sequence, remaining, full, alpha);
    }

    /// <summary>The sampled position (0 to 1) of channel <paramref name="channel"/> in the last draw, or -1 when it drew nothing.</summary>
    public float ClipFrameOf(int channel) => _channels[channel].Clip is null ? -1f : _channels[channel].ClipFrame;

    /// <summary>The channels for this draw. <paramref name="tickAlpha"/> 1 draws the last tick's state.</summary>
    public ReadOnlySpan<ChannelPose> Update(ViewModelAnim anim, AnimSampler sampler, float dt, float tickAlpha = 1f)
    {
        ArgumentNullException.ThrowIfNull(anim);
        ArgumentNullException.ThrowIfNull(sampler);
        Array.Clear(_channels);
        for (int c = 0; c < ViewModelAnim.ChannelCount; c++)
        {
            Name sequence = anim.Sequence(c);
            float remaining = anim.Remaining(c);
            if (sequence != _sequence[c] || remaining > _remaining[c] + 1e-4f)
            {
                // Only for sets without a native entry tween. The original merc clips already meet locomotion in the
                // same visible pose. Blending their local joints would move the support hand off its grip.
                if (c == 0 && !_sequence[c].IsNone && IsLanding(sequence) && anim.TweenTime(c) <= 0f)
                    _landingBlendLeft = LandingBlendSeconds;
                else if (c == 0)
                    _landingBlendLeft = 0f;
                // A new clip, or the same one-shot played again: its length at its play rate (what remains now when
                // the clip's data is not known).
                float full = anim.Data(c).Seconds(anim.Rate(c)) + anim.TweenTime(c);
                _duration[c] = full > remaining ? full : remaining;
                _loopTime[c] = 0f;
            }

            _sequence[c] = sequence;
            _remaining[c] = remaining;
            bool backward = anim.IsBackward(c);
            if (sequence == ViewModelClips.FirstDrawStEd2)
                ViewModelClips.ResolveDrawDirection(ref sequence, ref backward, sampler.Has("FirstHolsterStFd2"));
            string clipName = sequence.ToString();
            if (sequence.IsNone || sampler.Find(clipName) is not { } clip)
            {
                continue;
            }

            float alpha = c == 0 ? 1f : anim.Alpha(c);
            if (alpha <= 0f)
            {
                continue;
            }

            float fps = clip.NativeFrameRate ?? DefaultFps;
            int frames = Math.Max(1, (int)MathF.Round(clip.Length * fps) + 1);
            float last = (frames - 1f) / frames;
            bool loop = anim.IsAnimating(c) && remaining <= 0f;
            float frame;
            float tweenLeft = 0f;
            if (loop)
            {
                // LoopAnim's rate scales the clip's own frame rate (the merc's walk loop runs at 0.006 x their speed).
                _loopTime[c] += dt * anim.Rate(c);
                frame = _loopTime[c] * fps / frames;
                frame -= MathF.Floor(frame);
            }
            else
            {
                float drawn = DrawnRemaining(anim, c, tickAlpha);
                float clipSeconds = MathF.Max(0f, _duration[c] - anim.TweenTime(c));
                // UE2's negative frame tweens toward the first key before the clip clock starts.
                // Advancing the landing pose during this blend skips its deepest gun dip.
                tweenLeft = MathF.Max(0f, drawn - clipSeconds);
                float progress = clipSeconds > 0f ? 1f - (drawn / clipSeconds) : 1f;
                frame = Math.Clamp(progress, 0f, 1f) * last;
            }

            float clipFrame = backward ? MathF.Max(0f, last - frame) : frame;
            _channels[c] = new ChannelPose
            {
                Clip = clip,
                Sequence = clipName,
                Frame = tweenLeft > 0f && anim.TweenTime(c) > 0f
                    ? -tweenLeft / (anim.TweenTime(c) * frames)
                    : c == 0 && _landingBlendLeft > 0f
                    ? -_landingBlendLeft / (LandingBlendSeconds * frames) : frame,
                ClipFrame = clipFrame,
                Frames = frames,
                Fps = fps,
                Alpha = alpha,
                StartBone = 0,
                Loop = loop,
            };
        }

        _landingBlendLeft = MathF.Max(0f, _landingBlendLeft - MathF.Max(0f, dt));
        return _channels;
    }
}
