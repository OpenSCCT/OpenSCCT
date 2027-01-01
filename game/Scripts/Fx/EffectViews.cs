using OpenScctGame.Render.Materials;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Physics.Collision;
using OpenScct.Provenance;
using OpenScctGame.Render;
using OpenScctGame.Render.Data;
using OpenScctGame.Render.Particles;

namespace OpenScctGame.Fx;

/// <summary>
/// The gameplay effects (docs/EFFECTS.md): Emitter actors, static-mesh actors such as grenades and mines, effects the
/// original's script spawns on each drawing machine, and flash lights. Only reads the client world, after each tick.
/// </summary>
public sealed partial class EffectViews : Node3D
{
    private const int DT_StaticMesh = 8;

    // The effect classes, for the light defaults of a spawned cosmetic emitter.
    private static readonly UcClassIndex Classes = new(CorePackage.Info, EnginePackage.Info, SBasePackage.Info);

    // By class path: the defaults of a spawned class that gives light (bDynamicLight with a light type), else null.
    private readonly Dictionary<string, Actor?> _lightDefaults = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<Actor, Tracked> _tracked = new(ReferenceEqualityComparer.Instance);
    private readonly List<Loose> _loose = [];
    private readonly List<Actor> _gone = [];
    private readonly List<LightEntry> _worldLights = [];
    private ParticleTrace? _trace;
    private Level? _level;
    private uint _seed = 1;

    public EffectViews()
    {
        Name = "Effects";
    }

    public FxLibrary? Library
    {
        get => _library;
        set
        {
            _library = value;
            _effectOfClass.Clear();
        }
    }

    private FxLibrary? _library;
    private readonly Dictionary<UcClassInfo, FxClass?> _effectOfClass = [];

    /// <summary>The effect of an actor's class, kept per class: most actors have none and are asked again every tick.</summary>
    private FxClass? EffectOf(Actor actor, FxLibrary library)
    {
        UcClassInfo cls = actor.GetUcClass();
        if (!_effectOfClass.TryGetValue(cls, out FxClass? effect)) _effectOfClass[cls] = effect = library.Find(cls.Path);
        return effect;
    }

    /// <summary>The drawn pawns, for effects attached to a bone (AttachToBone).</summary>
    public OpenScctGame.Views.PawnViews? Pawns { get; set; }

    /// <summary>The map, for lighting the meshes of thrown gadgets.</summary>
    public RenderMap? Map { get; set; }

    public Dictionary<string, int> Started { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, int> MeshesShown { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, int> PeakParticles { get; } = new(StringComparer.Ordinal);

    /// <summary>Lights other views add for the next <see cref="Draw"/> only (the muzzle flashes' lights).</summary>
    public List<LightEntry> ExtraLights { get; } = [];

    private FlareLights? _flares;
    private float _flareTime;

    /// <summary>The burning flares' shadowed lights (made with the first flare).</summary>
    private FlareLights Flares
    {
        get
        {
            if (_flares is null)
            {
                _flares = new FlareLights { Name = "FlareLights" };
                AddChild(_flares);
            }

            return _flares;
        }
    }

    /// <summary>Flares lit last frame and how many of them had a cube shadow (0, 0 before the first flare).</summary>
    public (int Lit, int Shadowed) FlareStats => _flares is null ? (0, 0) : (_flares.Lit, _flares.Shadowed);

    /// <summary>Flash lights the last <see cref="Draw"/> handed to the world's dynamic lights.</summary>
    public int WorldLit { get; private set; }

    /// <summary>The most flash lights lighting the world at once so far.</summary>
    public int PeakWorldLit { get; private set; }

    /// <summary>Particles drawn by the last <see cref="Draw"/>.</summary>
    public int Particles { get; private set; }

    public int LiveSystems
    {
        get
        {
            int n = _loose.Count;
            foreach (Tracked t in _tracked.Values)
            {
                n += t.View is null ? 0 : 1;
            }

            return n;
        }
    }

    public int LiveMeshes
    {
        get
        {
            int n = 0;
            foreach (Tracked t in _tracked.Values)
            {
                n += t.Mesh is { Visible: true } ? 1 : 0;
            }

            return n;
        }
    }

    /// <summary>Classes asked for that the converted effects do not have.</summary>
    public HashSet<string> Missing { get; } = new(StringComparer.Ordinal);

    /// <summary>The live particles of one effect class, actor-backed and spawned.</summary>
    public int ParticlesOf(string cls)
    {
        int n = 0;
        foreach (Tracked t in _tracked.Values)
        {
            if (t.View is { } v && t.Class == cls)
            {
                n += v.Drawn;
            }
        }

        foreach (Loose l in _loose)
        {
            if (l.Class == cls)
            {
                n += l.View.Drawn;
            }
        }

        return n;
    }

    /// <summary>The mesh node shown for an actor, or null.</summary>
    public MeshInstance3D? MeshOf(Actor actor) => _tracked.TryGetValue(actor, out Tracked? t) ? t.Mesh : null;

    /// <summary>After a client tick: finds the new effect actors and the ones that went.</summary>
    public void OnTick(Level level) => OnTick(level, null, null);

    internal void OnTick(Level level, NetConnection? demoConnection, Func<Actor, float>? restoredAge)
    {
        ArgumentNullException.ThrowIfNull(level);
        ResponsiveSmokeRenderer.Publish(Map, level);
        if (OpenScct.Game.Equipment.GadgetWorld.Collision(level.Info) is { } collision)
        {
            Map?.Emitters?.SetCollisionWorld(collision);
        }

        if (Library is not { Available: true } lib)
        {
            return;
        }

        if (!ReferenceEquals(level, _level))
        {
            _level = level;
            _trace = TraceOf(level);
            foreach (Puddle p in _puddles)
            {
                p.Node.QueueFree();
            }

            _puddles.Clear();

            // Puddles the map places (PrisD) exist from the load. The map's render draws them.
            _placedPuddles.Clear();
            foreach (SFlaque placed in level.AllActors<SFlaque>())
            {
                _placedPuddles.Add(placed);
            }
        }

        _gone.Clear();
        foreach ((Actor a, Tracked t) in _tracked)
        {
            if (a.bDeleteMe)
            {
                _gone.Add(a);
            }
        }

        foreach (Actor a in _gone)
        {
            Tracked t = _tracked[a];
            if (a is Emitter { Killed: true } && t.View is { } killed)
            {
                // Emitter.Kill: nothing new spawns. The live particles die out where the emitter was.
                killed.Sim.Kill();
                _loose.Add(new Loose(killed, t.Class, PlaceOf(a), a.Rotation, float.PositiveInfinity, autoDestroy: true));
                t.View = null;
            }

            t.View?.Free();
            t.Mesh?.QueueFree();
            t.Light?.QueueFree();
            if (t.Trail is { } trail)
            {
                // The frag's Explode destroys its trail. Others stay where the grenade went (SetBase, LifeSpan).
                if (a is SProjFrag)
                {
                    trail.Life = 0f;
                }
                else
                {
                    trail.Follow = null;
                }
            }

            _tracked.Remove(a);
        }

        foreach (Actor a in level.AllActors<Actor>())
        {
            if (a.bDeleteMe || a.bNoDelete || a.bStatic || _tracked.ContainsKey(a) || DrawnByOwnView(a))
            {
                continue;
            }

            if (a is Ps2Modem modem)
            {
                _tracked[a] = new Tracked(a, nameof(Ps2Modem)) { Mesh = MeshFor(modem, lib) };
                continue;
            }
            if (a is Ps2ModemEffect modemEffect)
            {
                _tracked[a] = new Tracked(a, nameof(Ps2ModemEffect)) { View = StartPs2ModemEffect(modemEffect) };
                continue;
            }
            if (EffectOf(a, lib) is not { } fx)
            {
                continue;
            }

            var t = new Tracked(a, a.GetUcClass().Name);
            _tracked[a] = t;
            if (OpenScctGame.Views.GlassBreakViews.ReplacesEmitter(level, a)) continue;
            // The shared volume shader draws the responsive smoke. Never draw both clouds. Other emitters stay here.
            if (a is SSmokeEmitter && SmokeRenderCache.UsesVolume(level)) continue;
            // The same actor gets the same stream on linear playback and after rebuilding its channel.
            uint? seed = demoConnection?.FindActorChannel(a) is { } channel
                ? channel.NetGuid * 2246822519u
                : null;
            switch (fx.Kind)
            {
                case "emitter" when a is SSpawnableEmitter spawnable:
                    t.View = StartSpawnable(spawnable, fx, seed);
                    break;
                case "emitter" when a is Emitter:
                    t.View = Start(fx, a.GetUcClass().Name, a is SSprinklerEmitter { SplashHeight: { } splash } ? SprinklerSplash(fx, splash) : null, seed);
                    if (a is SFlicFlocEmitter flicFloc && t.View is { } flicView)
                    {
                        HookFlicFloc(t, flicFloc, flicView);
                    }

                    // A dynamic light emitter (the flare and its trail) also lights its surroundings.
                    if (a.bDynamicLight)
                    {
                        t.Light = LightFor(a);
                    }

                    break;
                case "projectile" or "mine" or "gadget" or "beam" when a.DrawType == (EDrawType)DT_StaticMesh:
                case "decal" when a is SFlaque && !_placedPuddles.Contains(a) && a.DrawType == (EDrawType)DT_StaticMesh:
                    // A sprinkler's puddle (the map's own placed puddles are drawn with the map).
                    t.Mesh = MeshFor(a, lib);
                    if (a is SMinePoison && t.Mesh is { } casing && _poisonMineLed is { } led)
                    {
                        t.PoisonMineLed = MountPoisonMineLed(casing, led);
                        t.PoisonMineLed.Hide();
                    }
                    t.Trail = TrailFor(a, seed);
                    break;
                case "light":
                    t.Light = LightFor(a);
                    break;
            }

            if (restoredAge is not null && (t.View is not null || t.Trail is not null))
            {
                float age = restoredAge(a);
                if (t.View is { } view && age > 0f)
                {
                    FVector at = PlaceOf(a);
                    if (a is SFlicFlocEmitter flicFloc) ApplyFlicFloc(t, flicFloc, view);
                    view.Sim.RestoreDemoAge(age, at, a.Rotation, a.Velocity);
                }
                if (t.Trail is { } trail && age > 0f) RestoreLooseAge(trail, age);
            }
        }
    }

    /// <summary>
    /// Actors another view draws: <see cref="SpyLaserView"/>, <see cref="OpenScctGame.Render.MercLaserView"/> and
    /// <see cref="LaserTriggerView"/> (tripwires and mine beams). Drawing them here too would double every beam.
    /// </summary>
    private static bool DrawnByOwnView(Actor a) =>
        a is SLaserBeam_MineLaser || (a is SLaserBeam && a.Owner is SWeaponAttaque or SGadTorcheLaser or SLaserTrigger);

    /// <summary>Starts an effect class at a place. Null when it has no converted sub-emitters.</summary>
    public ParticleSystemSim? Spawn(string cls, FVector location, FRotator rotation, Actor? follow = null) =>
        SpawnLoose(cls, location, rotation, follow)?.View.Sim;

    internal bool RestoreDemoEmitter(string cls, FVector location, FRotator rotation, float age)
    {
        if (!float.IsFinite(age) || age < 0f || age > ParticleSystemSim.MaxDemoWarmupSeconds) return false;
        if (Library?.Find(cls)?.Float("LifeSpan") is > 0f and var life && age >= life) return true;
        if (SpawnLoose(cls, location, rotation, null) is not { } loose) return false;
        RestoreLooseAge(loose, age);
        if (LooseExpired(loose))
        {
            loose.View.Free();
            _loose.RemoveAt(_loose.Count - 1);
        }
        return true;
    }

    private static void RestoreLooseAge(Loose loose, float age)
    {
        loose.Age = age;
        if (age < loose.Life)
            loose.View.Sim.RestoreDemoAge(age, loose.Location, loose.Rotation, default);
    }

    private Loose? SpawnLoose(string cls, FVector location, FRotator rotation, Actor? follow, uint? seed = null)
    {
        if (Library is not { Available: true } lib)
        {
            return null;
        }

        if (lib.Find(cls) is not { } fx)
        {
            Missing.Add(cls);
            return null;
        }

        if (Start(fx, cls, seed: seed) is not { } view)
        {
            Missing.Add(cls);
            return null;
        }

        float life = fx.Float("LifeSpan");
        var loose = new Loose(view, ShortName(cls), location, rotation, life > 0f ? life : float.PositiveInfinity, fx.Bool("AutoDestroy"))
        {
            Follow = follow,
            LightDefaults = LightDefaultsOf(cls),
        };
        _loose.Add(loose);
        if (loose.Class == "SEffectWaterPipe")
        {
            StartPuddle(location, rotation);
        }

        return loose;
    }

    /// <summary>
    /// SEffectWaterPipe.PostBeginPlay: a shot water pipe puts an SFlaque puddle on a floor that is not water. The
    /// puddle grows, then shrinks after 4 s. Each drawing machine has its own (RemoteRole None).
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "SEffectWaterPipe.PostBeginPlay: Trace(Location - vect(0, 0, 300) + X * 30, Location + X * 30, true); not on SURFACE_MediumWater or SURFACE_DeepWater; Spawn(SFlaque, Hit + vect(0, 0, 3), yaw only); SetTimer(4.0)")]
    [Provenance(ProvenanceKind.Estimated, "The puddle is drawn by the view, without the SFlaque actor's collision (bBlockPlayers)")]
    private void StartPuddle(FVector location, FRotator rotation)
    {
        if (_level is null || OpenScct.Game.Equipment.GadgetWorld.Collision(_level.Info) is not { } world ||
            Library?.Mesh(PuddleMesh, lit: true) is not { } mesh)
        {
            return;
        }

        rotation.GetAxes(out FVector x, out _, out _);
        FVector start = location + (x * PuddleAhead);
        FVector end = start - new FVector(0f, 0f, PuddleTraceDepth);
        if (!world.LineCheck(out FCheckResult hit, null, end, start, FVector.Zero, (ETraceFlags)OpenScct.Game.Movement.MovementK.TraceScriptActors) ||
            !hit.bHit)
        {
            return;
        }

        var surface = (ESurfaceType)hit.SurfaceType;
        if (surface is ESurfaceType.SURFACE_MediumWater or ESurfaceType.SURFACE_DeepWater)
        {
            return;
        }

        var puddle = new Puddle(hit.Location + new FVector(0f, 0f, PuddleRaise), new FRotator(0, rotation.Yaw, 0))
        {
            Node = new MeshInstance3D { Name = "SFlaque", Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off },
        };
        AddChild(puddle.Node);
        puddle.Place();
        if (Map is { } map)
        {
            ActorLighting.Apply(puddle.Node, map.LightActor(puddle.Location, 64f, 0));
        }

        _puddles.Add(puddle);
        MeshesShown["SFlaque"] = MeshesShown.GetValueOrDefault("SFlaque") + 1;
    }

    /// <summary>SFlaque.Tick for the view's puddles, and the 4 s timer that starts the shrinking.</summary>
    private void TickPuddles(float dt)
    {
        for (int i = _puddles.Count - 1; i >= 0; i--)
        {
            Puddle p = _puddles[i];
            p.Age += dt;
            if (!p.Reduced && p.Age >= PuddleGrowTime)
            {
                p.Reduced = true;
                p.Variation = PuddleShrinkRate;
            }

            FVector scale = p.Scale;
            scale.X += p.Variation * dt;
            scale.Y += p.Variation * dt;
            if (scale.X < PuddleMaxScale)
            {
                p.Scale = scale;
                p.Place();
            }

            if (scale.X < PuddleMinScale)
            {
                p.Node.QueueFree();
                _puddles.RemoveAt(i);
            }
        }
    }

    private const string PuddleMesh = "SEffectStatic.water.Flaque";

    [Provenance(ProvenanceKind.Decoded, "SEffectWaterPipe.PostBeginPlay: X * 30.0")]
    private const float PuddleAhead = 30f;

    [Provenance(ProvenanceKind.Decoded, "SEffectWaterPipe.PostBeginPlay: vect(0, 0, 300)")]
    private const float PuddleTraceDepth = 300f;

    [Provenance(ProvenanceKind.Decoded, "SEffectWaterPipe.PostBeginPlay: vect(0, 0, 3)")]
    private const float PuddleRaise = 3f;

    [Provenance(ProvenanceKind.Decoded, "SEffectWaterPipe.PostBeginPlay: SetTimer(4.0, false)")]
    private const float PuddleGrowTime = 4f;

    [Provenance(ProvenanceKind.Decoded, "SFlaque.Grow: variation = 0.1")]
    private const float PuddleGrowRate = 0.1f;

    [Provenance(ProvenanceKind.Decoded, "SFlaque.Reduce: variation = -0.01")]
    private const float PuddleShrinkRate = -0.01f;

    [Provenance(ProvenanceKind.Decoded, "SFlaque.Tick: the scale is applied while X < 1.5; Destroy once X < 0.1")]
    private const float PuddleMaxScale = 1.5f;

    [Provenance(ProvenanceKind.Decoded, "SFlaque.Tick: Destroy once X < 0.1")]
    private const float PuddleMinScale = 0.1f;

    private readonly List<Puddle> _puddles = [];
    private readonly HashSet<Actor> _placedPuddles = new(ReferenceEqualityComparer.Instance);

    /// <summary>A puddle of the view (SFlaque). DrawScale3D starts at the class default (0.1, 0.1, 1).</summary>
    private sealed class Puddle(FVector location, FRotator rotation)
    {
        public FVector Location { get; } = location;

        public FRotator Rotation { get; } = rotation;

        public FVector Scale { get; set; } = new(0.1f, 0.1f, 1f);

        public float Variation { get; set; } = PuddleGrowRate;

        public float Age { get; set; }

        public bool Reduced { get; set; }

        public required MeshInstance3D Node { get; init; }

        public void Place() => Node.Transform = UeSpace.TransformToGodot(Location, Rotation, Scale, default);
    }

    /// <summary>Steps demo particles on the playback tick, including ticks run during a seek.</summary>
    internal void AdvanceDemo(float dt)
    {
        foreach (Tracked t in _tracked.Values)
            if (t.View is { } view) AdvanceTracked(t, view, PlaceOf(t.Actor), dt);
        AdvanceLoose(dt);
        TickPuddles(dt);
        _flareTime += dt;
    }

    private static void AdvanceTracked(Tracked tracked, ParticleSystemView view, FVector location, float dt)
    {
        Actor actor = tracked.Actor;
        tracked.Place = location;
        if (actor is SFlicFlocEmitter flicFloc) ApplyFlicFloc(tracked, flicFloc, view);
        view.Sim.Step(dt, location, actor.Rotation, actor.Velocity);
    }

    private readonly Plane[] _frustum = new Plane[6];

    /// <summary>Each frame: draws particles, meshes and lights. Live play also steps its effects here.</summary>
    public void Draw(float dt, FVector cameraLocation, FRotator cameraRotation, int rendMap, bool demoPlayback = false)
    {
        dt = Math.Clamp(dt, 0f, 0.1f);
        ParticleCamera camera = ParticleCamera.From(cameraLocation, cameraRotation);
        ReadOnlySpan<Plane> frustum = default;
        if (GetViewport()?.GetCamera3D() is { } view3D)
        {
            ViewFrustum.Read(view3D, _frustum);
            frustum = _frustum;
        }

        int total = 0;
        foreach (Tracked t in _tracked.Values)
        {
            Actor a = t.Actor;
            if (t.View is { } view)
            {
                FVector at = PlaceOf(a);
                if (!demoPlayback) AdvanceTracked(t, view, at, dt);
                view.Root.Visible = !a.bHidden;
                view.Draw(new ParticleOwner(at, a.Rotation, a.Velocity, view.Sim.GlobalOffset), camera, frustum);
                total += view.Drawn;
                Peak(t.Class, view.Drawn);
            }

            if (t.Mesh is { } mesh)
            {
                FVector scale = a.DrawScale3D * a.DrawScale;
                bool onBone = BoneMeshFrame(a, scale, out Transform3D boneFrame, out bool pawnShown, out bool pawnShadowOnly);
                mesh.Transform = onBone ? boneFrame : UeSpace.TransformToGodot(a.Location, a.Rotation, scale, a.PrePivot);
                bool visionOnly = a.bHideInNormalVision;
                mesh.Visible = !a.bHidden && (!visionOnly || rendMap is 36 or 38) && (!onBone || pawnShown);
                // The mask shows even while its oxygen is off. Hide it until its wearer and bone have replicated.
                if (a is SGasMask)
                {
                    mesh.Visible &= onBone && a.AttachmentBone == OpenScct.Game.Equipment.K.GasMaskBone &&
                        a.Instigator is SBasePawn { Health: > 0, bDeleteMe: false } wearer &&
                        ReferenceEquals(a.Base, wearer);
                    if (mesh.Visible && Map is { } maskMap)
                    {
                        // Sample the light at the worn mask. A small ambient lift keeps it readable against the black
                        // balaclava.
                        Aabb maskBounds = mesh.Transform * mesh.Mesh.GetAabb();
                        ActorLighting.Apply(mesh, maskMap.LightActor(UeSpace.ToUe(maskBounds.GetCenter()),
                            MathF.Max(8f, maskBounds.Size.Length() * UeSpace.UnitsPerMetre * 0.5f),
                            Math.Max(a.AmbientGlow, (byte)64)));
                    }
                }
                if (a is SBackPack)
                {
                    // Carried equipment shows with any gadget selected. Hide the backpack until its wearer has
                    // replicated.
                    mesh.Visible &= onBone && a.AttachmentBone == OpenScct.Game.Equipment.K.BackPackBone &&
                        a.Instigator is SBasePawn { bDeleteMe: false } carrier && ReferenceEquals(a.Base, carrier);
                    if (mesh.Visible && Map is { } backpackMap)
                    {
                        Aabb bounds = mesh.Transform * mesh.Mesh.GetAabb();
                        ActorLighting.Apply(mesh, backpackMap.LightActor(UeSpace.ToUe(bounds.GetCenter()),
                            MathF.Max(8f, bounds.Size.Length() * UeSpace.UnitsPerMetre * 0.5f), a.AmbientGlow));
                    }
                }
                // In first person it follows the body to the shadow-only layer (SimPawnView.SetShadowOnly).
                mesh.Layers = onBone && pawnShadowOnly ? RenderLayers.ShadowOnly : RenderLayers.World;
                Vector4 vision = GameplayObjects.VisionOf(a);
                if (vision != t.Vision)
                {
                    t.Vision = vision;
                    OpenScctGame.Render.InstanceParams.Set(mesh, GameplayObjects.VisionActorParameter, vision);
                }

                ApplySkins(t, a, mesh);
                if (t.PoisonMineLed is { } led)
                {
                    led.Visible = a is SMinePoison { IsHacked: true };
                    if (led.Visible && mesh.Visible) SkinMaterial(_proximityMineLightPath, a.Level.TimeSeconds);
                }
            }

            if (t.Light is { } light)
            {
                PlaceLight(light, a);
                if (light.Visible)
                {
                    LightEntry entry = WorldLightOf(a, light.LightEnergy * 255f);
                    if (a is SFlareEmitter)
                    {
                        // The burning flare lights what it can see, in every zone, with shadows (FlareLights).
                        Flares.Add(a, entry, cameraLocation);
                    }
                    else
                    {
                        _worldLights.Add(entry);
                    }
                }
            }
        }

        // Spawned emitters that give light (the Shocker's impact sparks) light the world while they live.
        foreach (Loose l in _loose)
        {
            if (l.LightDefaults is { } d)
            {
                _worldLights.Add(SpawnedLightOf(d, l.Location));
            }
        }

        // Flash lights light the world as the map's dynamic lights do. They reach actors from the next frame.
        _worldLights.AddRange(ExtraLights);
        ExtraLights.Clear();
        Map?.WorldLights.SetSpawned(_worldLights);
        Map?.ActorLighting.SetSpawned(_worldLights);
        if (!demoPlayback) _flareTime += dt;
        _flares?.Flush(_flareTime);
        WorldLit = Map?.WorldLights.SpawnedCount ?? 0;
        PeakWorldLit = Math.Max(PeakWorldLit, WorldLit);
        _worldLights.Clear();

        if (!demoPlayback) AdvanceLoose(dt);
        for (int i = _loose.Count - 1; i >= 0; i--)
        {
            Loose l = _loose[i];
            l.View.Draw(new ParticleOwner(l.Location, l.Rotation, default, l.View.Sim.GlobalOffset), camera, frustum);
            total += l.View.Drawn;
            Peak(l.Class, l.View.Drawn);
        }

        Particles = total;
        if (!demoPlayback) TickPuddles(dt);
    }

    private void AdvanceLoose(float dt)
    {
        for (int i = _loose.Count - 1; i >= 0; i--)
        {
            Loose l = _loose[i];
            l.Age += dt;
            if (l.Follow is { bDeleteMe: false } f)
            {
                l.Location = f.Location;
                l.Rotation = f.Rotation;
            }

            if (LooseExpired(l))
            {
                l.View.Free();
                _loose.RemoveAt(i);
                continue;
            }

            l.View.Sim.Step(dt, l.Location, l.Rotation, default);
        }
    }

    private static bool LooseExpired(Loose loose) =>
        loose.Age >= loose.Life || (loose.AutoDestroy && loose.View.Sim.AllDead && loose.Age > 0.1f);

    private void Peak(string cls, int drawn)
    {
        if (drawn > PeakParticles.GetValueOrDefault(cls))
        {
            PeakParticles[cls] = drawn;
        }
    }

    private ParticleSystemView? Start(FxClass fx, string name, Func<int, string, JsonElement?>? change = null, uint? seed = null)
    {
        uint randomSeed = seed ?? _seed++ * 2246822519u;
        ParticleSystemSim? sim = change is null ? Library!.CreateSystem(fx.Path, randomSeed) : Library!.CreateSystem(fx.Path, randomSeed, change);
        if (sim is null)
        {
            return null;
        }

        sim.Trace = _trace;
        Started[ShortName(fx.Path)] = Started.GetValueOrDefault(ShortName(fx.Path)) + 1;
        return new ParticleSystemView(sim, Library, this, name, fx.Float("HeatOpacity", RenderK.DefaultHeatOpacity));
    }

    /// <summary>
    /// A damaged gameplay object's effect (SGamePlayObject.SpawnDamageEmitter), with the sub-emitter from the object's
    /// SpawnableObjects entry. A Scaled entry scales the start box by the object's DrawScale3D.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "SGamePlayObject.SpawnDamageEmitter: ResetOnTrigger = true, TriggerDisabled = false, StartLocationRange *= DrawScale3D when Scaled, Trigger(), Emitters[0] = SpawnParticle")]
    [Provenance(ProvenanceKind.Estimated, "The script scales the map's shared sub-emitter in place, so in the original each later spawn of a Scaled entry compounds the scale; the port scales once")]
    private ParticleSystemView? StartSpawnable(SSpawnableEmitter a, FxClass fx, uint? seed)
    {
        if (a.Emitters.Count == 0 || a.Emitters[0].Path is not { } path)
        {
            return null;
        }

        if (Map?.Emitters is not { } mapFx || !mapFx.SpawnParticles.TryGetValue(path, out FxSubEmitter? sub))
        {
            Missing.Add(path);
            return null;
        }

        FVector? scale = null;
        if (a.Owner is SGamePlayObject gpo)
        {
            foreach (FSpawnInfo info in gpo.SpawnableObjects)
            {
                if (ReferenceEquals(info.SpawnedActor, a) && info.Scaled)
                {
                    scale = gpo.DrawScale3D;
                }
            }
        }

        JsonElement? Get(string name)
        {
            switch (name)
            {
                case "ResetOnTrigger":
                    return JsonTrue;
                case "TriggerDisabled":
                    return JsonFalse;
                case "StartLocationRange" when scale is { } s:
                    FxRangeVector r = sub.TryGet(name, out JsonElement v) ? FxRangeVector.From(v, default) : default;
                    return ScaledRange(r, s);
            }

            return sub.TryGet(name, out JsonElement value) ? value : null;
        }

        ParticleParams p = ParticleParams.From(sub.Class, sub.ObjectPath, Get, sub.Texture);
        if (p.MaxParticles <= 0)
        {
            return null;
        }

        var settings = new ParticleSystemParams(a.AutoDestroy, a.AutoReset, default, default);
        var sim = new ParticleSystemSim([p], settings, seed ?? _seed++ * 2246822519u) { Trace = _trace };
        sim.Trigger();
        string name = a.GetUcClass().Name;
        Started[name] = Started.GetValueOrDefault(name) + 1;
        return new ParticleSystemView(sim, mapFx, this, name, fx.Float("HeatOpacity", RenderK.DefaultHeatOpacity));
    }

    /// <summary>SSprinklerEmitter.PreBeginPlay: splashes (Emitters[1]) start at the floor below.</summary>
    [Provenance(ProvenanceKind.Decoded, "SSprinklerEmitter.PreBeginPlay: Emitters[1].StartLocationRange.Z.Min = Max = HitLocation.Z - Location.Z")]
    private static Func<int, string, JsonElement?> SprinklerSplash(FxClass fx, float height)
    {
        FxRangeVector r = fx.Sources.Count > 1 && fx.Sources[1].TryGet("StartLocationRange", out JsonElement v)
            ? FxRangeVector.From(v, default)
            : default;
        JsonElement range = ScaledRange(r with { Z = new FxRange(height, height) }, new FVector(1f, 1f, 1f));
        return (i, n) => i == 1 && n == "StartLocationRange" ? range : null;
    }

    private static readonly JsonElement JsonTrue =JsonDocument.Parse("true").RootElement.Clone();
    private static readonly JsonElement JsonFalse = JsonDocument.Parse("false").RootElement.Clone();

    private static JsonElement ScaledRange(FxRangeVector r, FVector s)
    {
        string Range(FxRange x, float k) => string.Create(CultureInfo.InvariantCulture, $"{{\"Min\":{x.Min * k},\"Max\":{x.Max * k}}}");
        return JsonDocument.Parse($"{{\"X\":{Range(r.X, s.X)},\"Y\":{Range(r.Y, s.Y)},\"Z\":{Range(r.Z, s.Z)}}}").RootElement.Clone();
    }

    /// <summary>The launch trail script spawns for a thrown grenade on every drawing machine (not for a quick throw).</summary>
    [Provenance(ProvenanceKind.Decoded, "SProjSmoke / SProjChaffe / SProjFlashBang / SProjPhospho.PostBeginPlay: SSmokeLaunchEmitter unless QuickLaunch; SProjFrag.PostBeginPlay: SFragLaunchEmitter (Level.NetMode != NM_DedicatedServer)")]
    private Loose? TrailFor(Actor a, uint? seed)
    {
        string? cls = a switch
        {
            SProjGrenade { bHidden: true } => null,
            SProjFrag => "SBase.SFragLaunchEmitter",
            SProjGrenade { QuickLaunch: true } => null,
            SProjSmoke or SProjChaffe or SProjFlashBang or SProjPhospho => "SBase.SSmokeLaunchEmitter",
            _ => null,
        };
        return cls is null ? null : SpawnLoose(cls, a.Location, a.Rotation, a, seed);
    }

    private MeshInstance3D? MeshFor(Actor a, FxLibrary lib)
    {
        // The taser's beam (bIgnoreEchelonLighting, additive glow) is drawn unlit.
        bool lit = !a.bUnlit && a is not STazerEmitter;
        Mesh? mesh = a is Ps2Modem && Map is { } sourceMap && !a.StaticMesh.IsNone
            ? GameplayObjects.MeshFor(sourceMap, a.StaticMesh.Path!, unlit: !lit)
            : a.StaticMesh.IsNone ? null : lib.Mesh(a.StaticMesh.Path, lit);
        if (mesh is null)
        {
            Missing.Add(a.StaticMesh.Path ?? a.GetUcClass().Path);
            return null;
        }

        var node = new MeshInstance3D
        {
            Name = a.GetUcClass().Name,
            Mesh = mesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Transform = UeSpace.TransformToGodot(a.Location, a.Rotation, a.DrawScale3D * a.DrawScale, a.PrePivot),
        };
        AddChild(node);
        if (lit && Map is { } map)
        {
            Aabb box = node.Transform * mesh.GetAabb();
            float radius = UeSpace.UnitsPerMetre * box.Size.Length() * 0.5f;
            ActorLighting.Apply(node, map.LightActor(a.Location, MathF.Max(radius, 8f), a.AmbientGlow));
        }

        string name = a is Ps2Modem ? nameof(Ps2Modem) : a.GetUcClass().Name;
        MeshesShown[name] = MeshesShown.GetValueOrDefault(name) + 1;
        return node;
    }

    /// <summary>
    /// Applies run-time Skins (SMineProx swaps LightOn and LightOff into Skins[1]). Additive and translucent skins draw
    /// added and unlit. Other slots keep the mesh's material.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "Additive and translucent run-time skins are drawn unlit; drawn as their diffuse texture, including exported animation frames")]
    private void ApplySkins(Tracked t, Actor a, MeshInstance3D mesh)
    {
        int slots = mesh.GetSurfaceOverrideMaterialCount();
        if (a is not SMines) slots = Math.Min(a.Skins.Count, slots);
        if (t.Skins.Length != slots)
        {
            t.Skins = new Material?[slots];
        }

        int amberSlot = a is SMines { IsHacked: true } ? MineLightSlot(a) : -1;
        for (int i = 0; i < slots; i++)
        {
            AssetRef skin = i < a.Skins.Count ? a.Skins[i] : default;
            Material? material = SkinMaterial(skin.Path, a.Level.TimeSeconds);
            if (i == amberSlot && (a is not SMineProx prox || skin == prox.LightOn) &&
                (material ?? mesh.Mesh.SurfaceGetMaterial(i)) is ShaderMaterial light &&
                _amberMineLights.TryGetValue(light, out ShaderMaterial? amber))
            {
                material = amber;
            }

            if (material == t.Skins[i])
            {
                continue;
            }

            t.Skins[i] = material;
            mesh.SetSurfaceOverrideMaterial(i, material);
        }
    }

    private static int MineLightSlot(Actor mine) => mine switch
    {
        SMineProx or SMineLaser => 1,
        SMinePoison => 0,
        _ => -1,
    };

    private readonly Dictionary<ShaderMaterial, ShaderMaterial> _amberMineLights = [];
    private string? _proximityMineLightPath;
    private QuadMesh? _poisonMineLed;

    /// <summary>Build the hacked LED variants and draw them in the loading viewport before any mine can be hacked.</summary>
    internal void PreloadMineLights(Node3D samples)
    {
        if (DisplayServer.GetName() == "headless" || Library is not { Available: true } lib) return;

        float x = -0.45f;
        foreach (SMines mine in new SMines[] { new SMineProx(), new SMineLaser(), new SMinePoison() })
        {
            int slot = MineLightSlot(mine);
            if (lib.Mesh(mine.StaticMesh.Path, lit: !mine.bUnlit) is not { } mesh || slot >= mesh.GetSurfaceCount())
                continue;
            bool poison = mine is SMinePoison;
            if (poison && _poisonMineLed is null) continue;

            Material? material = mine is SMineProx prox ? SkinMaterial(prox.LightOn.Path, 0f) : mesh.SurfaceGetMaterial(slot);
            if (material is not ShaderMaterial stock) continue;

            if (!_amberMineLights.TryGetValue(stock, out ShaderMaterial? amber))
            {
                amber = MakeAmberMineLight(stock, poison);
                if (amber is null) continue;
                _amberMineLights.Add(stock, amber);
            }

            if (mine is SMineProx proxy)
            {
                _proximityMineLightPath = proxy.LightOn.Path;
                _poisonMineLed ??= new QuadMesh { Size = Vector2.One * 0.046f, Material = amber };
            }

            var sample = new MeshInstance3D
            {
                Mesh = mesh,
                Position = new Vector3(x, 0f, 0f),
                Rotation = new Vector3(0f, -MathF.PI / 2f, 0f),
                Scale = Vector3.One * 2f,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            sample.SetSurfaceOverrideMaterial(slot, amber);
            samples.AddChild(sample);
            if (poison && _poisonMineLed is { } led) MountPoisonMineLed(sample, led);
            x += 0.45f;
        }
    }

    private static MeshInstance3D MountPoisonMineLed(MeshInstance3D casing, QuadMesh mesh)
    {
        // Just above the poison mine's original right-hand LED, facing out from the casing.
        var led = new MeshInstance3D
        {
            Mesh = mesh,
            Position = UeSpace.ToGodot(new FVector(2.8f, -2.41f, 2.65f)),
            Rotation = new Vector3(0f, MathF.PI / 2f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        casing.AddChild(led);
        return led;
    }

    private static ShaderMaterial? MakeAmberMineLight(ShaderMaterial stock, bool poison)
    {
        string textureParam = stock is EffectMaterial ? "effect_texture" : "tex_diffuse";
        if (stock.GetShaderParameter(textureParam).AsGodotObject() is not Texture2D texture) return null;

        using Image image = texture.GetImage();
        if (image is null || image.IsEmpty()) return null;
        int width = image.GetWidth();
        int height = image.GetHeight();
        // On poison mines the old LED is painted into the casing. Darken that spot so the new light has a clean off frame.
        int left = poison ? width * 75 / 128 : 0;
        int right = poison ? width * 81 / 128 : width;
        int top = poison ? height * 43 / 128 : 0;
        int bottom = poison ? height * 49 / 128 : height;
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++)
            {
                Color texel = image.GetPixel(x, y);
                float red = texel.R - texel.G;
                if (red <= 0.05f) continue;
                Color replacement = poison
                    ? new Color(texel.G, texel.G, texel.G, texel.A)
                    : new Color(texel.R - 0.03f * red, texel.G + 0.63f * red,
                        MathF.Max(0f, texel.B - 0.45f * red), texel.A);
                image.SetPixel(x, y, replacement);
            }
        }

        if (image.HasMipmaps()) image.GenerateMipmaps();
        var amber = (ShaderMaterial)stock.Duplicate();
        amber.SetShaderParameter(textureParam, ImageTexture.CreateFromImage(image));
        return amber;
    }

    private readonly Dictionary<string, Material?> _skinMaterials = new(StringComparer.OrdinalIgnoreCase);

    internal Material? SkinMaterial(string? path, float time)
    {
        if (path is null || Library is not { Available: true } lib || (!lib.TextureAdditive(path) && !lib.TextureTranslucent(path)))
        {
            return null;
        }

        if (!_skinMaterials.TryGetValue(path, out Material? material))
        {
            material = lib.Texture(lib.AnimationForSkin(path)?.Texture ?? lib.TexturePng(path)) is { } texture
                ? new EffectMaterial
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    // UE translucent glow uses screen blending. Adding also keeps its black background transparent.
                    BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                    AlbedoTexture = texture,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                }
                : null;
            _skinMaterials[path] = material;
        }

        if (material is EffectMaterial animated && lib.AnimationForSkin(path) is { } animation)
        {
            int frame = (int)(MathF.Max(time, 0f) * animation.Fps) % animation.Frames;
            animated.Uv1Scale = new Vector3(1f / animation.Columns, 1f / animation.Rows, 1f);
            Vector3 offset = new((float)(frame % animation.Columns) / animation.Columns,
                (float)(frame / animation.Columns) / animation.Rows, 0f);
            if (offset != animated.Uv1Offset)
            {
                animated.Uv1Offset = offset;
                if (_amberMineLights.TryGetValue(animated, out ShaderMaterial? amber))
                    amber.SetShaderParameter("effect_uv_offset", offset);
            }
        }
        return material;
    }

    private OmniLight3D LightFor(Actor a)
    {
        var light = new OmniLight3D { Name = a.GetUcClass().Name, ShadowEnabled = false };
        AddChild(light);
        PlaceLight(light, a);
        string name = a.GetUcClass().Name;
        Started[name] = Started.GetValueOrDefault(name) + 1;
        return light;
    }

    /// <summary>Places a flash light. The frag's fades from 255 to 0 over fTempsDisparition.</summary>
    [Provenance(ProvenanceKind.Decoded, "SFlashLight_FragGrenade tick (game 0x10abd280): LightBrightness = 255 - (TimeSeconds - fDateDepart) / fTempsDisparition x 255")]
    [Provenance(ProvenanceKind.Estimated, "The world's own light model is not fed by these lights; a Godot omni light of the hue stands in, energy brightness / 255")]
    private static void PlaceLight(OmniLight3D light, Actor a)
    {
        light.GlobalPosition = UeSpace.ToGodot(a.Location);
        float brightness = a.LightBrightness;
        if (a is SFlashLight_FragGrenade frag && frag.fTempsDisparition > 0f)
        {
            brightness = 255f - ((a.Level.TimeSeconds - frag.fDateDepart) / frag.fTempsDisparition * 255f);
        }

        // Light actors are bHidden (Engine.Light defaults) and still light their surroundings.
        light.Visible = (int)a.LightType != 0 && brightness > 0f;
        light.LightColor = Color.FromHsv(a.LightHue / 255f, a.LightSaturation / 255f, 1f);
        light.LightEnergy = Math.Clamp(brightness / 255f, 0f, 8f);
        light.OmniRange = UeSpace.LengthToGodot(RenderK.LightRadiusUnits * (a.LightRadius + 1f));
    }

    /// <summary>A spawned light as a dynamic world light at <paramref name="brightness"/>.</summary>
    [Provenance(ProvenanceKind.Estimated, "The world falloff, gain and radius are those of the map's dynamic lights (docs/RENDERING.md#dynamic-lights)")]
    private LightEntry WorldLightOf(Actor a, float brightness) => new(
        a.GetUcClass().Name, a.Location, a.Rotation, brightness, a.LightHue, a.LightSaturation, a.LightRadius, a.LightCone,
        (int)a.LightEffect, 1, true, true, true, true, null, a.LightPeriod, a.LightPhase, a.bAffectOwnZoneOnly)
    {
        // SFlashLight lights only its own zone. The burning flare goes to FlareLights, which handles what it can see.
        ZoneIndex = Map?.ZoneIndexAt(a.Location) ?? -1,
    };

    /// <summary>The defaults of a spawned class that gives light, such as SSparkShocker, else null.</summary>
    [Provenance(ProvenanceKind.Decoded, "SSparkShocker / SSparkShockerMetal defaults: bDynamicLight, LT_Blink, LightBrightness 150, LightHue 145, LightSaturation 174, LightRadius 1.8 / 5, AutoDestroy")]
    private Actor? LightDefaultsOf(string cls)
    {
        if (!_lightDefaults.TryGetValue(cls, out Actor? a))
        {
            a = Classes.Find(cls)?.Create() as Actor;
            if (a is not { bDynamicLight: true } || a.LightType == ELightType.LT_None)
            {
                a = null;
            }

            _lightDefaults[cls] = a;
        }

        return a;
    }

    /// <summary>A spawned emitter's own light, from its class defaults. LT_Blink sparks blink.</summary>
    [Provenance(ProvenanceKind.Estimated, "The world falloff, gain and radius are those of the map's dynamic lights (docs/RENDERING.md#dynamic-lights)")]
    private LightEntry SpawnedLightOf(Actor d, FVector at) => new(
        d.GetUcClass().Name, at, default, d.LightBrightness, d.LightHue, d.LightSaturation, d.LightRadius, d.LightCone,
        (int)d.LightEffect, (int)d.LightType, true, true, true, true, null, d.LightPeriod, d.LightPhase, d.bAffectOwnZoneOnly)
    {
        ZoneIndex = Map?.ZoneIndexAt(at) ?? -1,
    };

    /// <summary>
    /// The drawn frame of a static mesh on a pawn's bone. False when not attached or the bone is not drawn.
    /// <paramref name="pawnShadowOnly"/> is true for the own pawn in first person.
    /// </summary>
    private bool BoneMeshFrame(Actor a, FVector scale, out Transform3D frame, out bool pawnShown, out bool pawnShadowOnly)
    {
        frame = default;
        pawnShown = false;
        pawnShadowOnly = false;
        if (a.AttachmentBone.IsNone || a.Base is not SBasePawn pawn || Pawns is null || !Pawns.TryGetBone(pawn, a.AttachmentBone, out Transform3D bone))
        {
            return false;
        }

        Basis boneBasis = bone.Basis.Orthonormalized();
        Basis basis = boneBasis * UeSpace.RotationToGodot(a.RelativeRotation) * Basis.FromScale(UeSpace.DirectionToGodot(scale));
        Vector3 origin = bone.Origin + (boneBasis * UeSpace.ToGodot(a.RelativeLocation)) - (basis * UeSpace.ToGodot(a.PrePivot));
        frame = new Transform3D(basis, origin);
        Views.SimPawnView? view = Pawns.ViewOf(pawn);
        pawnShown = view?.Visible ?? false;
        pawnShadowOnly = view?.ShadowOnly ?? false;
        return true;
    }

    /// <summary>Where an effect is drawn. One attached to a bone follows the drawn skeleton.</summary>
    private FVector PlaceOf(Actor a)
    {
        if (!a.AttachmentBone.IsNone && (a.Base ?? a.Owner) is SBasePawn pawn && Pawns is not null &&
            Pawns.TryGetBone(pawn, a.AttachmentBone, out Transform3D bone))
        {
            if (a.RelativeLocation.IsZero())
            {
                return UeSpace.ToUe(bone.Origin);
            }

            return UeSpace.ToUe(bone.Origin + (bone.Basis.Orthonormalized() * UeSpace.ToGodot(a.RelativeLocation)));
        }

        if (!a.AttachmentBone.IsNone && a.Base is SWeaponDefense { bDeleteMe: false } weapon)
        {
            return WeaponBonePlace(weapon, a);
        }

        return a.Location;
    }

    /// <summary>An effect on a merc gun's bone, at the simulation's place of that bone.</summary>
    [Provenance(ProvenanceKind.Estimated, "The gun's FX bone is the simulation's estimate (GetBoneCoords), not the drawn first-person gun's bone")]
    private static FVector WeaponBonePlace(SWeaponDefense weapon, Actor a)
    {
        FCoords c = OpenScct.Game.Combat.CombatServices.Ports(weapon).BoneCoords(weapon, a.AttachmentBone);
        FVector r = a.RelativeLocation;
        return c.Origin + (c.XAxis * r.X) + (c.YAxis * r.Y) + (c.ZAxis * r.Z);
    }

    private static string ShortName(string cls) => cls[(cls.LastIndexOf('.') + 1)..];

    /// <summary>The particle collision trace on the client's collision (level and world geometry, flags 0x84).</summary>
    private static ParticleTrace? TraceOf(Level level)
    {
        if (OpenScct.Game.Equipment.GadgetWorld.Collision(level.Info) is not { } world)
        {
            return null;
        }

        return (FVector start, FVector end, out FVector hit, out FVector normal) =>
        {
            if (world.LineCheck(out FCheckResult r, null, end, start, FVector.Zero, (ETraceFlags)ParticleK.TraceFlags) && r.bHit)
            {
                hit = r.Location;
                normal = r.Normal;
                return true;
            }

            hit = default;
            normal = default;
            return false;
        };
    }

    private sealed class Tracked(Actor actor, string cls)
    {
        public Actor Actor { get; } = actor;

        public string Class { get; } = cls;

        public ParticleSystemView? View { get; set; }

        public MeshInstance3D? Mesh { get; set; }

        public MeshInstance3D? PoisonMineLed { get; set; }

        public OmniLight3D? Light { get; set; }

        public Loose? Trail { get; set; }

        /// <summary>The override last put on each surface of <see cref="Mesh"/> (null: the mesh's own material).</summary>
        public Material?[] Skins { get; set; } = [];

        /// <summary>The vision values last written to <see cref="Mesh"/> (NaN: none yet).</summary>
        public Vector4 Vision { get; set; } = new(float.NaN, 0f, 0f, 0f);

        /// <summary>Where the particle system was placed this frame.</summary>
        public FVector Place { get; set; }

        /// <summary>An SFlicFlocEmitter's restarts and triggers already applied to the drawn copy.</summary>
        public int FlicSplashStarts { get; set; }

        public int FlicDripStarts { get; set; }

        public int FlicPuffTriggers { get; set; }
    }

    private sealed class Loose(ParticleSystemView view, string cls, FVector location, FRotator rotation, float life, bool autoDestroy)
    {
        public ParticleSystemView View { get; } = view;

        public string Class { get; } = cls;

        public FVector Location { get; set; } = location;

        public FRotator Rotation { get; set; } = rotation;

        public float Life { get; set; } = life;

        public bool AutoDestroy { get; } = autoDestroy;

        public float Age { get; set; }

        public Actor? Follow { get; set; }

        /// <summary>The class defaults whose light this effect gives while it lives (null: no light).</summary>
        public Actor? LightDefaults { get; init; }
    }
}
