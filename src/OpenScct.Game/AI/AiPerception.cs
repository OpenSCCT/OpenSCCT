using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>The vision mode a bot looks through (PlayerController.RendMap values).</summary>
public enum AiVisionMode : byte
{
    Normal = 5,
    Night = 34,
    Thermal = 36,
    Motion = 37,
    Emf = 38,
}

/// <summary>What one look at a target found.</summary>
public readonly record struct AiSighting(bool Visible, float Strength, float Distance, float Light, bool InFocus)
{
    /// <summary>Only the shimmer of a camo suit (<see cref="AiShimmer"/>): a place, no body.</summary>
    public bool Shimmer { get; init; }
}

/// <summary>
/// Sight as a player has it: a target is seen only through the observer's own view (the controller's rotation and
/// FovAngle), along an open line from the eye (the level geometry and movers, smoke clouds for the modes that draw
/// them), within range, and lit enough for the vision mode: in normal view by the pawn lighting rule on the side that
/// faces the observer plus every torch on it; night vision boosts the light; thermal shows heat through smoke and in
/// the dark, fading with depth; motion vision retains the blurred normal scene, supplemented by the tracker's locks;
/// EMF shows only electronics (a spy with its weapon out, its
/// goggles on, binoculars, a spy bullet, a cloak or a phosphorus mark), up to its fog and through what the EMF picture
/// draws see-through (<see cref="AiEmfView"/>). Nothing hidden is read (no position of a pawn
/// out of view, no state of another player's controller).
/// </summary>
public static class AiSight
{
    private static readonly float[] HeightFractions = [0.8f, 0.1f, -0.7f];

    /// <summary>
    /// Tests the rectangular view, with the renderer's 4:3 reference FOV and Hor+ at a fixed 16:9 bot viewport.
    /// Both axes and pitch matter; a circular cone incorrectly cuts off the picture's corners.
    /// </summary>
    public static bool InView(FVector to, FRotator view, float fovDegrees)
    {
        view.GetAxes(out FVector forward, out FVector right, out FVector up);
        float depth = to | forward;
        float vertical = SvmMath.Tan(SvmMath.Clamp(fovDegrees, 1f, 170f) * (MathF.PI / 360f)) * 0.75f;
        return depth > 0f && MathF.Abs(to | right) <= depth * vertical * (16f / 9f) && MathF.Abs(to | up) <= depth * vertical;
    }

    /// <summary>The visible body's centre; a prone model is below its unchanged collision cylinder's centre.</summary>
    public static FVector BodyCenter(Pawn pawn) => pawn is SBasePawn { bLyingOnGround: true }
        ? pawn.Location - new FVector(0f, 0f, pawn.CollisionHeight * MercAiK.LyingAimDrop)
        : pawn.Location;

    /// <summary>The eye of <paramref name="pawn"/> (its location raised by the stance's eye height).</summary>
    public static FVector Eye(Pawn pawn)
    {
        ArgumentNullException.ThrowIfNull(pawn);
        return pawn.Location + new FVector(0f, 0f, pawn.bIsCrouched ? AiK.EyeHeightCrouched : AiK.EyeHeightStanding);
    }

    /// <summary>The RendMap of <paramref name="pc"/>, with 0 (goggles never switched) read as normal view (5).</summary>
    public static int RendMapOf(PlayerController pc)
    {
        ArgumentNullException.ThrowIfNull(pc);
        return pc.RendMap == 0 ? SGoggle.REN_DynLight : pc.RendMap;
    }

    /// <summary>The vision mode of <paramref name="pc"/>.</summary>
    public static AiVisionMode ModeOf(PlayerController pc)
    {
        ArgumentNullException.ThrowIfNull(pc);
        return pc.RendMap switch
        {
            SGoggle.REN_NightVision => AiVisionMode.Night,
            SGoggle.REN_ThermalVision => AiVisionMode.Thermal,
            SGoggle.REN_MotionTrackingVision => AiVisionMode.Motion,
            SGoggle.REN_EMFVision => AiVisionMode.Emf,
            _ => AiVisionMode.Normal,
        };
    }

    /// <summary>
    /// One look from <paramref name="eye"/> along <paramref name="view"/> (horizontal FOV <paramref name="fovDegrees"/>)
    /// at <paramref name="target"/>. <paramref name="zoom"/> is how much larger than the default view the screen
    /// shows the scene (the merc's scope): a target shows as one that much nearer, in range and in how lit it must be.
    /// </summary>
    public static AiSighting Look(AiWorld world, FVector eye, FRotator view, float fovDegrees, AiVisionMode mode, Pawn target,
        AiDifficulty difficulty, float zoom = 1f)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(difficulty);
        // A camo suit that is up shows whole in EMF, in any light, and in night vision, which no merc has. The normal view
        // has the shimmer of it. The motion pass draws nothing of him.
        bool cloaked = mode is not (AiVisionMode.Emf or AiVisionMode.Night) && IsCloaked(target);
        if (cloaked && mode != AiVisionMode.Normal)
        {
            return default;
        }

        bool emf = mode == AiVisionMode.Emf;
        if (emf && target is SPawnAttaque electronics && !PawnVision.IsSpyEmfVisible(electronics))
        {
            return default;
        }

        FVector center = BodyCenter(target);
        FVector to = center - eye;
        float distance = to.Size();
        if (cloaked && distance >= AiShimmer.Range)
        {
            return default;
        }

        if (distance < 1f)
        {
            return new AiSighting(true, 1f, distance, 1f, true);
        }

        // Focus controls attention, rather than clipping the picture to a cone round the actor's centre.
        FVector forward = view.Vector();
        float cos = (to | forward) / distance;
        float angle = SvmMath.Acos(SvmMath.Clamp(cos, -1f, 1f)) * (180f / MathF.PI);
        bool inFocus = angle <= difficulty.FocusHalfAngle;
        float range = difficulty.SightRange * (inFocus ? 1f : difficulty.PeripheralFactor);
        if (mode == AiVisionMode.Thermal)
        {
            range = SvmMath.Min(range, AiK.ThermalRange);
        }

        // The EMF pass has a fog of its own, by true distance: the scope does not see past it.
        float fog = emf ? AiEmfView.FogLeaves(distance) : 1f;
        if (fog <= 0f)
        {
            return default;
        }

        // Through the scope the picture is larger: the target is judged at the distance it appears at.
        float shown = distance / SvmMath.Max(1f, zoom);
        if (shown > range)
        {
            return default;
        }

        // Test the actual body samples against both the view and collision. A visible head/shoulder or prone torso
        // still counts when the collision centre is off screen. Prone samples follow the body along the floor.
        // Only the spy's thermal view supplies a body through smoke. Merc EMF and tracker
        // modes must not refresh a hidden body's pose; tracker brackets are handled separately.
        bool smokeBlocks = mode != AiVisionMode.Thermal;
        int open = 0;
        float shows = 0f;
        bool prone = target is SBasePawn { bLyingOnGround: true };
        FVector along = new FRotator(0, target.Rotation.Yaw, 0).Vector();
        FVector across = new FRotator(0, target.Rotation.Yaw + 16384, 0).Vector();
        const int samples = 5;
        for (int i = 0; i < samples; i++)
        {
            FVector p = i < 3
                ? prone ? center + along * ((i - 1) * target.CollisionHeight * 0.55f)
                    : center + new FVector(0f, 0f, target.CollisionHeight * HeightFractions[i])
                : center + across * ((i == 3 ? -1f : 1f) * target.CollisionRadius * 0.7f);
            if (InView(p - eye, view, fovDegrees) && (emf ? world.EmfThrough(eye, p) : world.LineOpen(eye, p) ? 1f : 0f) is > 0f and var through &&
                !(smokeBlocks && world.SmokeBetween(eye, p)))
            {
                open++;
                shows += through;
            }
        }

        if (open == 0)
        {
            return default;
        }

        float exposure = open / (float)samples;
        if (cloaked)
        {
            float seenBy = AiShimmer.Light(world, target, eye);
            // The scope enlarges the picture, not the shift, and nobody notices it out of the corner of his eye.
            float centre = angle > difficulty.FocusHalfAngle ? 0f : SvmMath.Lerp(1f, AiShimmer.EdgeShare, angle / difficulty.FocusHalfAngle);
            float shimmer = AiShimmer.Strength(distance, BotSpeed(target), seenBy, difficulty.LightThreshold) * centre * exposure;
            return shimmer < AiShimmer.Least ? default : new AiSighting(true, shimmer, distance, seenBy, true) { Shimmer = true };
        }

        float light = 0f;
        float strength;
        switch (mode)
        {
            case AiVisionMode.Thermal:
                // Pawns are hot (HeatIntensity 1): seen in the dark, through smoke at 0.8 (HeatOpacity 0.2).
                strength = 1f - shown / AiK.ThermalRange;
                if (world.SmokeBetween(eye, target.Location))
                {
                    strength *= 0.8f;
                }

                break;
            case AiVisionMode.Emf:
                // A faint picture behind something see-through takes longer to make out.
                strength = (1f - shown / (range + 1f)) * fog * SvmMath.Min(1f, shows / open * AiK.EmfThroughGain);
                break;
            case AiVisionMode.Motion:
                // The renderer still draws the normal scene (docs/RENDERING.md, vision modes). The blurred colour
                // pass reduces detail; its tracker adds sharp brackets, but is not the only way to see a body.
                light = world.LightOn(target, eye);
                strength = LitStrength(light, shown, difficulty) * AiK.MotionSightFactor;
                break;
            case AiVisionMode.Night:
                light = (world.LightOn(target, eye) + AiK.NightBoost) * AiK.NightGain;
                strength = LitStrength(light, shown, difficulty);
                break;
            default:
                light = world.LightOn(target, eye);
                strength = LitStrength(light, shown, difficulty);
                if (BotSpeed(target) > AiK.RunSpeed * 0.7f)
                {
                    strength *= 1.5f;
                }

                break;
        }

        // Close enough to touch is measured on the floor, not from the eye: a crouched or lying body at the feet is
        // 100 to 150 uu below a standing merc's eye, and the "dark shape shows" rule never held for it.
        if (mode is AiVisionMode.Normal or AiVisionMode.Night or AiVisionMode.Motion && distance < 250f && SvmMath.Sqrt(to.X * to.X + to.Y * to.Y) < 100f)
        {
            strength = SvmMath.Max(strength, 0.5f);
        }

        // A suit fading in or out hides him in proportion.
        if (mode is not (AiVisionMode.Emf or AiVisionMode.Night) && target.GlassEffect > 0)
        {
            strength *= 1f - (target.GlassEffect / 255f);
        }

        // Eyes catch movement: a spy sitting still in poor light takes twice the time to make out.
        if (mode is AiVisionMode.Normal or AiVisionMode.Motion && target is SPawnAttaque && strength < 0.5f && BotSpeed(target) < AiK.StillSpeed)
        {
            strength *= AiK.StillSightFactor;
        }

        strength *= exposure * (inFocus ? 1f : difficulty.PeripheralFactor);
        strength = SvmMath.Clamp(strength, 0f, 1f);
        return new AiSighting(strength > 0.02f, strength, distance, light, inFocus);
    }

    /// <summary>
    /// How well a target with light level <paramref name="light"/> shows at <paramref name="distance"/>: the level it
    /// needs grows from half the threshold at the observer to three times it at 2500 uu.
    /// </summary>
    public static float LitStrength(float light, float distance, AiDifficulty difficulty)
    {
        ArgumentNullException.ThrowIfNull(difficulty);
        float needed = difficulty.LightThreshold * (0.5f + distance / 1000f);
        if (distance < 100f)
        {
            // Close enough to touch: a dark shape still shows.
            return SvmMath.Clamp(SvmMath.Max(0.5f, light / SvmMath.Max(0.001f, needed)), 0f, 1f);
        }

        // Dim visible bodies accumulate evidence slowly. The old subtraction made every target below half the
        // threshold completely invisible, however long the merc watched it. Below an eighth he is part of the dark:
        // without that limit the meter filled in any trace of light, given time, and a hidden spy was always found.
        float ratio = light / SvmMath.Max(0.001f, needed);
        return ratio < AiK.DarkestSeen ? 0f : SvmMath.Min(ratio, 1f);
    }

    /// <summary>
    /// The camo suit of <paramref name="target"/> is up: asked for, and past the flicker it comes up with (or already
    /// drawn as full glass).
    /// </summary>
    public static bool IsCloaked(Pawn target) => target is SPawnAttaque spy && (spy.GlassEffect == byte.MaxValue ||
        spy.DesiredGlassEffect == byte.MaxValue && spy.Level.TimeSeconds - spy.PerturbationStartTime >= spy.PerturbationDuration);

    private static float BotSpeed(Pawn p) => SvmMath.Sqrt(p.Velocity.X * p.Velocity.X + p.Velocity.Y * p.Velocity.Y);
}

/// <summary>
/// A merc bot in motion vision sees what its own goggle tracker shows a player (spec/equipment/motion-tracking.md):
/// the tracker (SGoggle.MotionTrackingVision, run by the game's own scan on the bot's controller) locks pawns that
/// move at 150 uu/s or more within range and in sight, and a lock's bracket is drawn while it lasts, following the
/// locked pawn, when the pawn is in front of the view. A lock out of view is only the detect sound, which gives no
/// direction. This class reads only tracker brackets; ordinary body sight
/// through the motion pass is evaluated separately by <see cref="AiSight"/>.
/// </summary>
public sealed class AiMotionSense
{
    /// <summary>The tracker of <paramref name="pc"/>'s goggles while it is active, else null.</summary>
    public static SMotionTrackingVision? Tracker(SPlayerController pc)
    {
        ArgumentNullException.ThrowIfNull(pc);
        return pc.Goggle?.MotionTrackingVision is { } t && t.IsActive() ? t : null;
    }

    /// <summary>
    /// True while the tracker draws a bracket on <paramref name="target"/>: a lock on it that is still held or
    /// fading (EndTime + OutTime not passed), with the pawn within the view's horizontal FOV (plus its box).
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "RenderMotionTracking 0x10a31fb0: every lock with an actor is drawn while in front (ScreenPosition1.Z < 1) until GetActors removes it")]
    public static bool Shows(SMotionTrackingVision tracker, Pawn target, FVector eye, FRotator view, float fovDegrees)
    {
        ArgumentNullException.ThrowIfNull(tracker);
        ArgumentNullException.ThrowIfNull(target);
        int i = tracker.FindLock(target);
        if (i < 0)
        {
            return false;
        }

        FVector to = target.Location - eye;
        float d = to.Size();
        if (d < 1f)
        {
            return true;
        }

        float cos = (to | view.Vector()) / d;
        float angle = SvmMath.Acos(SvmMath.Clamp(cos, -1f, 1f)) * (180f / MathF.PI);
        float box = SvmMath.Atan2(SvmMath.Max(target.CollisionRadius, SMotionTrackingVisionK.BoxMinExtent), d) * (180f / MathF.PI);
        return angle <= fovDegrees * 0.5f + box;
    }

    /// <summary>One look through the tracker: what <see cref="Shows"/> says, as a sighting of full strength.</summary>
    public AiSighting Look(SPlayerController pc, FVector eye, FRotator view, float fovDegrees, Pawn target)
    {
        ArgumentNullException.ThrowIfNull(pc);
        ArgumentNullException.ThrowIfNull(target);
        if (Tracker(pc) is not { } tracker || !Shows(tracker, target, eye, view, fovDegrees))
        {
            return default;
        }

        return new AiSighting(true, 1f, (target.Location - eye).Size(), 0f, true);
    }
}

/// <summary>One noise a bot may hear this tick.</summary>
public readonly record struct AiNoise(FVector Location, float Radius, float Volume, Actor? Source, Pawn? Instigator, bool FromMakeNoise, float Time, Name What = default);

/// <summary>
/// The noises of the level, gathered once a tick for every bot: MakeNoise calls through the decoded
/// CheckNoiseHearing (spec/native/make-noise.md: two noise slots per instigator, 0.2 s and 50 uu repeats dropped unless
/// louder), and the sounds the simulation played (PlaySound events, as a player hears them: radius 80 for 0, full
/// volume within the radius and R / (R + 0.5 (d - R)) beyond, spec/native/audio.md rule 11). The crouched and walking
/// footsteps (SW_FootCrouch, SW_FootWalk) resolve to no sound in the original and are not heard.
/// </summary>
public sealed class AiNoiseBoard : INoiseHearing
{
    private static readonly Name NAME_SW_FootCrouch = new("Sound_Persos.FootSteps.SW_FootCrouch");
    private static readonly Name NAME_SW_FootWalk = new("Sound_Persos.FootSteps.SW_FootWalk");

    private readonly List<AiNoise> _noises = new();
    private readonly List<AiNoise> _pending = new();
    private readonly Dictionary<Pawn, NoiseSlots> _slots = new(ReferenceEqualityComparer.Instance);

    private sealed class NoiseSlots
    {
        public float Time1 = -100f;
        public FVector Spot1;
        public float Loudness1;
        public float Time2 = -100f;
        public FVector Spot2;
        public float Loudness2;
    }

    /// <summary>The noises of the last tick.</summary>
    public IReadOnlyList<AiNoise> Noises => _noises;

    /// <summary>MakeNoise noises delivered so far (diagnostics).</summary>
    public int MakeNoiseCount { get; private set; }

    /// <summary>
    /// CheckNoiseHearing: the per-instigator repeat filter and slot update, then the noise is kept for the bots of the
    /// next tick.
    /// </summary>
    [UcNative("AActor::CheckNoiseHearing", Exe = 0x109f1a50)]
    [PortOf("eng:AActor::CheckNoiseHearing", Spec = "spec/native/make-noise.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "CheckNoiseHearing 0x109f1a50: slots, 0.2 s / 50 uu / 0.9 repeat filter, 0.18 s reuse")]
    public void CheckNoiseHearing(Actor NoiseMaker, Pawn Instigator, float Loudness)
    {
        ArgumentNullException.ThrowIfNull(NoiseMaker);
        ArgumentNullException.ThrowIfNull(Instigator);
        if (Instigator.Controller is null)
        {
            return;
        }

        float now = NoiseMaker.XLevel.TimeSeconds;
        if (!_slots.TryGetValue(Instigator, out NoiseSlots? s))
        {
            s = new NoiseSlots();
            _slots[Instigator] = s;
        }

        FVector at = NoiseMaker.Location;
        if (now - AiK.NoiseRepeatSeconds < s.Time1 && FVector.DistSquared(s.Spot1, at) < AiK.NoiseRepeatDistanceSquared &&
            Loudness * AiK.NoiseRepeatRatio <= s.Loudness1)
        {
            return;
        }

        if (now - AiK.NoiseRepeatSeconds < s.Time2 && FVector.DistSquared(s.Spot2, at) < AiK.NoiseRepeatDistanceSquared &&
            Loudness * AiK.NoiseRepeatRatio <= s.Loudness2)
        {
            return;
        }

        if (now - AiK.NoiseSlotSeconds > s.Time1)
        {
            Store1(s, now, at, Loudness);
        }
        else if (now - AiK.NoiseSlotSeconds > s.Time2)
        {
            s.Time2 = now;
            s.Spot2 = at;
            s.Loudness2 = Loudness;
        }
        else if ((FVector.DistSquared(s.Spot1, at) < AiK.NoiseRepeatDistanceSquared && s.Loudness1 <= Loudness) || s.Loudness2 <= Loudness)
        {
            Store1(s, now, at, Loudness);
        }

        MakeNoiseCount++;
        _pending.Add(new AiNoise(at, AiK.HearingThreshold * SvmMath.Sqrt(SvmMath.Max(0f, Loudness)), 1f, NoiseMaker, Instigator, true, now));
    }

    private static void Store1(NoiseSlots s, float now, FVector at, float loudness)
    {
        s.Time1 = now;
        s.Spot1 = at;
        s.Loudness1 = loudness;
    }

    /// <summary>Collects the last tick's sounds and MakeNoise noises (call once a tick, before the bots think).</summary>
    public void Gather(Level level)
    {
        ArgumentNullException.ThrowIfNull(level);
        _noises.Clear();
        _noises.AddRange(_pending);
        _pending.Clear();
        float now = level.TimeSeconds;
        foreach (ref readonly SimEvent e in level.World.Events.Current)
        {
            if (e.Kind != SimEventKind.PlaySound || e.What.IsNone || e.What == NAME_SW_FootCrouch || e.What == NAME_SW_FootWalk)
            {
                continue;
            }

            Actor? source = e.ActorId != 0 ? level.FindActor(e.ActorId) : null;
            Pawn? instigator = source as Pawn ?? source?.Instigator;
            float radius = e.Radius > 0f ? e.Radius : AiK.SoundDefaultRadius;
            _noises.Add(new AiNoise(e.Location, radius, e.Volume, source, instigator, false, now, e.What));
        }

        // Forget the slots of pawns that are gone.
        if (_slots.Count > 32)
        {
            _gone.Clear();
            foreach (Pawn p in _slots.Keys)
            {
                if (p.bDeleteMe)
                {
                    _gone.Add(p);
                }
            }

            foreach (Pawn p in _gone)
            {
                _slots.Remove(p);
            }
        }
    }

    private readonly List<Pawn> _gone = new();

    /// <summary>
    /// The loudness <paramref name="listener"/> hears <paramref name="noise"/> with (0 when not heard): a MakeNoise
    /// noise within its radius (HearingThreshold x sqrt(Loudness), halved through walls) reads 1 at the source and 0 at
    /// the radius; a sound reads its gain at the listener (halved through walls).
    /// </summary>
    public static float Heard(AiWorld world, in AiNoise noise, FVector listener, AiDifficulty difficulty)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(difficulty);
        float d = (noise.Location - listener).Size();
        // A source never plays louder than 1, whatever the call asked for (audio.md rule 10).
        float volume = SvmMath.Min(1f, noise.Volume);
        // Out of earshot even with an open line: no trace needed (every bot hears every noise every tick).
        if (noise.FromMakeNoise ? d >= noise.Radius * difficulty.HearingScale
            : volume * (d <= noise.Radius ? 1f : noise.Radius / (noise.Radius + AiK.SoundRolloff * (d - noise.Radius))) *
              difficulty.HearingScale < difficulty.SoundThreshold)
        {
            return 0f;
        }

        bool open = world.LineOpen(listener, noise.Location + new FVector(0f, 0f, 10f));
        if (noise.FromMakeNoise)
        {
            float radius = noise.Radius * difficulty.HearingScale * (open ? 1f : 0.5f);
            return d >= radius ? 0f : 1f - d / radius;
        }

        float r = noise.Radius;
        float gain = d <= r ? 1f : r / (r + AiK.SoundRolloff * (d - r));
        float heard = volume * gain * difficulty.HearingScale * (open ? 1f : 0.5f);
        return heard >= difficulty.SoundThreshold ? heard : 0f;
    }
}

/// <summary>How a contact was last known.</summary>
public enum AiContactSource : byte
{
    None,
    Seen,
    Heard,
    Told,
    Alert,

    /// <summary>A mark on the spy's radar from its heartbeat sensor (SpyGadgets.cs).</summary>
    Sensed,

    /// <summary>A sign of him on a merc's screen: dust from the ceiling, his pistol's laser (AiController.Signs.cs).</summary>
    Sign,
}

/// <summary>A visual snapshot. Remembered targets never supply their live pose after leaving sight.</summary>
public readonly record struct AiObservedPose(FVector Position, FVector Velocity, FRotator Rotation, float CollisionHeight,
    float EyeHeight, bool Alive, bool Downed, bool Finishable, bool OnFeet, bool StickySkinned)
{
    public FVector Feet => Position - new FVector(0f, 0f, CollisionHeight);

    public FVector Body => Downed ? Position - new FVector(0f, 0f, CollisionHeight * MercAiK.LyingAimDrop) : Position;

    public static AiObservedPose Capture(Pawn pawn)
    {
        SBasePawn? p = pawn as SBasePawn;
        // A clone passes for the spy it copies.
        bool alive = !AiMemory.IsDead(pawn);
        bool down = p?.bLyingOnGround == true;
        return new(pawn.Location, pawn.Velocity, pawn.Rotation, pawn.CollisionHeight,
            pawn.bIsCrouched ? AiK.EyeHeightCrouched : AiK.EyeHeightStanding, alive, down, p?.bCanBeTerminated == true,
            alive && pawn.Physics == EPhysics.PHYS_Walking && !down && p?.bSleeping != true && p?.bStickyShocking != true,
            p?.bStickySkinned == true);
    }
}

/// <summary>What a bot remembers of one enemy.</summary>
public sealed class AiContact
{
    public AiContact(Pawn pawn)
    {
        Pawn = pawn;
    }

    public Pawn Pawn { get; }

    /// <summary>Where the enemy was last believed to be, and when.</summary>
    public FVector Position;

    public float Time = -100f;

    /// <summary>Its velocity when last seen.</summary>
    public FVector Velocity;

    /// <summary>0 to 1: how sure the bot is the enemy is at <see cref="Position"/>.</summary>
    public float Confidence;

    /// <summary>0 to 1: the spotting meter; at 1 the enemy counts as seen.</summary>
    public float Spot;

    /// <summary>Seen this tick.</summary>
    public bool Visible;

    /// <summary>Seen this tick, and only as the shimmer of a camo suit.</summary>
    public bool Shimmers { get; internal set; }

    /// <summary>When the enemy was first seen in the current run of sightings (for the reaction time).</summary>
    public float VisibleSince = -1f;

    public AiContactSource Source;

    /// <summary>The last confirmed direct view of the body; tracker brackets and callouts cannot reveal posture.</summary>
    public AiObservedPose? Pose { get; internal set; }

    public float PoseTime { get; internal set; } = -100f;

    public float LastVisibleAt { get; internal set; } = -100f;

    public float LastConfirmedAt { get; internal set; } = -100f;

    /// <summary>Which way he went between reports of him at least 0.4 s apart, uu a second (steps coming nearer). Zero in sight.</summary>
    public FVector Drift { get; private set; }

    private FVector _driftFrom;
    private float _driftFromAt = -100f;

    /// <summary>Seen, or somewhere he cannot have come from the last place: nothing is known of his way yet.</summary>
    internal void NoDrift(FVector at, float now)
    {
        Drift = default;
        _driftFrom = at;
        _driftFromAt = now;
    }

    /// <summary>
    /// One more report of him. A walk makes several noises within one step: only places some time apart tell the way.
    /// </summary>
    internal void Drifts(FVector to, float now)
    {
        float between = now - _driftFromAt;
        if (between is >= 0f and < 0.4f) return;
        FVector way = between is > 0f and < 2.5f ? (to - _driftFrom) * (1f / between) : default;
        NoDrift(to, now);
        Drift = way;
    }

    public FVector BelievedEye => Position + new FVector(0f, 0f, Pose?.EyeHeight ?? AiK.EyeHeightStanding);

    public bool BodyVisible => Visible && Pose is not null && PoseTime >= LastVisibleAt;

    /// <summary>True once the spotting meter filled during the current run of sightings.</summary>
    public bool Confirmed => Spot >= 1f;
}

/// <summary>
/// A bot's memory of its enemies: positions from sight, hearing, teammates and HUD alerts, with the confidence
/// halving every <see cref="AiDifficulty.MemoryHalfLife"/> seconds without news.
/// </summary>
public sealed class AiMemory
{
    private readonly List<AiContact> _contacts = new();

    public IReadOnlyList<AiContact> Contacts => _contacts;

    public AiContact For(Pawn pawn)
    {
        ArgumentNullException.ThrowIfNull(pawn);
        foreach (AiContact c in _contacts)
        {
            if (ReferenceEquals(c.Pawn, pawn))
            {
                return c;
            }
        }

        var contact = new AiContact(pawn);
        _contacts.Add(contact);
        return contact;
    }

    public AiContact? Find(Pawn pawn)
    {
        foreach (AiContact c in _contacts)
        {
            if (ReferenceEquals(c.Pawn, pawn))
            {
                return c;
            }
        }

        return null;
    }

    /// <summary>Accumulates sight evidence and records only the pose the observer actually sees.</summary>
    public AiContact Observe(Pawn pawn, AiSighting sight, float now, float seconds, AiDifficulty difficulty, bool bodyVisible = true)
    {
        AiContact c = For(pawn);
        if (!sight.Visible)
        {
            c.Visible = c.Shimmers = false;
            return c;
        }

        // A brief occlusion or looking down at a knocked-down target must not restart identification from zero.
        bool recognized = now - c.LastConfirmedAt < 1.5f && c.Confidence > 0.2f;
        c.Shimmers = sight.Shimmer;
        if (sight.Shimmer)
        {
            // Something odd there. How sure he can be of it has a limit, and what he knew before fades to that.
            float level = SvmMath.Min(1.3f, sight.Strength / AiShimmer.Sure);
            c.Spot = c.Spot < level ? SvmMath.Min(level, c.Spot + (sight.Strength * seconds / SvmMath.Max(0.05f, difficulty.SpotSeconds)))
                : SvmMath.Max(level, c.Spot - (seconds / SvmMath.Max(0.1f, difficulty.SpotSeconds * 2f)));
            bodyVisible = false;
        }
        else
        {
            c.Spot = SvmMath.Min(1.5f, c.Spot + sight.Strength * seconds / SvmMath.Max(0.05f, difficulty.SpotSeconds));
            if (recognized)
            {
                c.Spot = SvmMath.Max(1f, c.Spot);
            }
        }

        if (c.VisibleSince < 0f || now - c.LastVisibleAt > 0.5f)
        {
            c.VisibleSince = now;
        }

        c.Visible = true;
        c.LastVisibleAt = now;
        if (c.Confirmed)
        {
            // A held tracker bracket exposes its position, but not hidden posture, facing or health.
            c.Velocity = bodyVisible ? pawn.Velocity
                : now > c.Time ? (pawn.Location - c.Position) / SvmMath.Max(0.01f, now - c.Time) : c.Velocity;
            c.Position = pawn.Location;
            c.Time = now;
            c.LastConfirmedAt = now;
            c.NoDrift(pawn.Location, now);
            c.Confidence = 1f;
            c.Source = AiContactSource.Seen;
            if (bodyVisible)
            {
                c.Pose = AiObservedPose.Capture(pawn);
                c.PoseTime = now;
            }
        }
        else
        {
            // This deliberately bypasses Report's visible-contact guard: the old call silently discarded every
            // partial sighting because Visible had just been set. A coarse location represents an unconfirmed shape.
            var shape = new FVector(MathF.Round(pawn.Location.X / 64f) * 64f, MathF.Round(pawn.Location.Y / 64f) * 64f,
                MathF.Round(pawn.Location.Z / 64f) * 64f);
            float sure = 0.3f * c.Spot;
            // A shape says little. It does not undo what a good look or a call said a moment ago: where he could have
            // got to since, it is him and the old certainty stands. Too far off, it counts only once it is the surer.
            bool him = CouldBe(c, shape, now);
            if (him || sure >= c.Confidence)
            {
                c.Position = shape;
                c.Time = now;
                c.Confidence = him ? SvmMath.Max(c.Confidence, sure) : sure;
                c.Source = AiContactSource.Seen;
            }
        }

        return c;
    }

    /// <summary>Ends a sight scan, including contacts whose old pawn no longer appears in the living-player list.</summary>
    public void EndLook(float now)
    {
        foreach (AiContact c in _contacts)
        {
            if (c.LastVisibleAt < now)
            {
                c.Visible = c.Shimmers = false;
            }
        }
    }

    /// <summary>Decays contacts from elapsed time, without consulting an unseen enemy's health or deletion state.</summary>
    public void Decay(float dt, AiDifficulty difficulty)
    {
        ArgumentNullException.ThrowIfNull(difficulty);
        float k = SvmMath.Exp(-0.6931472f * dt / SvmMath.Max(0.1f, difficulty.MemoryHalfLife));
        for (int i = _contacts.Count - 1; i >= 0; i--)
        {
            AiContact c = _contacts[i];
            if (!c.Visible)
            {
                c.Confidence *= k;
                c.Spot = SvmMath.Max(0f, c.Spot - dt / SvmMath.Max(0.1f, difficulty.SpotSeconds * 2f));
            }

            if (c.Confidence < 0.02f && c.Spot <= 0f)
            {
                _contacts.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Drops every contact whose pawn has died. Not hidden knowledge: the death message goes to every player
    /// (SGameInfo.BroadcastDeathMessage), so the whole server reads each kill on the HUD as it happens.
    /// </summary>
    public void ForgetDead()
    {
        for (int i = _contacts.Count - 1; i >= 0; i--)
        {
            if (IsDead(_contacts[i].Pawn))
            {
                _contacts.RemoveAt(i);
            }
        }
    }

    /// <summary>A spy's clone has no health and is there until it is deleted.</summary>
    public static bool IsDead(Pawn pawn) => pawn.bDeleteMe || pawn.Health <= 0 && pawn is not Svm.SpyClone;

    /// <summary>
    /// A report from outside sight (a noise, a teammate, an alert). A surer one is taken as it is. A weaker one a second
    /// or more after the last news moves the contact: where he could have got to meanwhile the old certainty stands,
    /// elsewhere it is taken for what it is worth, once it is worth at least half of what is remembered.
    /// </summary>
    public void Report(Pawn pawn, FVector position, float now, float confidence, AiContactSource source)
    {
        AiContact c = For(pawn);
        if (c.Visible && c.Confirmed || now <= c.Time)
        {
            return;
        }

        bool surer = confidence >= c.Confidence;
        bool him = CouldBe(c, position, now);
        if (surer || now - c.Time > 1f && (him || confidence >= c.Confidence * 0.5f))
        {
            if (him) c.Drifts(position, now);
            else c.NoDrift(position, now);
            c.Position = position;
            c.Velocity = default; // A position-only report cannot supply a new direction of travel.
            c.Time = now;
            c.Confidence = him ? SvmMath.Max(c.Confidence, confidence) : confidence;
            c.Source = source;
        }
    }

    /// <summary>He could have run from where the contact last was to <paramref name="at"/> since.</summary>
    private static bool CouldBe(AiContact c, FVector at, float now)
    {
        float reach = AiK.RunSpeed * SvmMath.Max(0f, now - c.Time) + AiK.SameContactRange;
        return (at - c.Position).SizeSquared() < reach * reach;
    }

    /// <summary>The surest contact, or null.</summary>
    public AiContact? Best()
    {
        AiContact? best = null;
        foreach (AiContact c in _contacts)
        {
            if (best is null || Rank(c) > Rank(best))
            {
                best = c;
            }
        }

        return best;
    }

    private static float Rank(AiContact c) => c.Confidence + (c.Visible && c.Confirmed ? 1f : 0f);

    public void Clear() => _contacts.Clear();
}
