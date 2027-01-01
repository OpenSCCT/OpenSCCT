using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using OpenScct.Content.Actors;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Match;
using OpenScct.Core.Uc;

namespace OpenScct.Content.Loading;

/// <summary>
/// Creates the actors of a map in the order a UE2 map load does:
/// <list type="number">
/// <item>Each record becomes the C# class the <see cref="Registry"/> names, or an <see cref="UnportedActor"/>.</item>
/// <item>Where the map's class table differs from the object's generated defaults, the table wins.</item>
/// <item>The record's props are applied by name (<see cref="PropApplier"/>) and the actors spawned in level order.
/// Actor references follow once every actor exists. A stored <c>Base</c> or <c>Owner</c> fires no events
/// (<see cref="Actor.SetLoadedBase"/>).</item>
/// <item>After the begin-play passes, <see cref="MapLoadResult.AttachStartupBases"/> resolves <c>AttachTag</c>.
/// <see cref="MapLoadResult.FindStartupBases"/> is the caller's job because it needs a collision world.</item>
/// </list>
/// The result counts everything that could not be applied.
/// </summary>
public sealed class MapLoader
{
    /// <summary>Props the loader applies itself, never through the member copy.</summary>
    private static readonly HashSet<string> s_loaderProps = new(AsciiCaseComparer.Instance) { "Base", "Owner", "Level" };

    /// <summary>
    /// Class defaults the loader never copies: placement (set per actor), engine bookkeeping and object internals.
    /// </summary>
    private static readonly HashSet<string> s_skipDefaults = new(AsciiCaseComparer.Instance)
    {
        "Tag", "Location", "Rotation", "Base", "Owner", "Level", "XLevel", "Region", "Attached", "Touching", "Name", "Class",
        "Outer", "ObjectFlags", "ObjectInternal", "bDeleteMe",
    };

    /// <summary>
    /// Class default plans by registry and class table. Loaders that share both reuse each other's plans, such as the
    /// server, client and bot worlds of one session.
    /// </summary>
    private static readonly ConditionalWeakTable<ActorClassRegistry, ConditionalWeakTable<ClassTable, PlanSet>> s_plans = new();

    private readonly PropApplier _applier = new();
    private PlanSet? _plans;
    private ClassTable? _plansTable;

    public MapLoader(ActorClassRegistry? registry = null)
    {
        Registry = registry ?? ActorClassRegistry.CreateDefault();
    }

    public ActorClassRegistry Registry { get; }

    /// <summary>Apply the map's class table on top of the generated defaults (default on).</summary>
    public bool ApplyClassDefaults { get; init; } = true;

    /// <summary>
    /// Loads <paramref name="map"/> into the world's level, with its rain volumes, match-size rules and mover timing.
    /// </summary>
    public MapLoadResult Load(World world, SvMap map)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(map);
        world.Level.SetService(RainVolumeLoader.Load(map.Root));
        bool ownLoad = !world.Level.IsLoading;
        if (ownLoad) world.Level.BeginLoad();
        MapLoadResult result = Load(world.Level, map.Gameplay, map.Classes);
        if (map.MoverPaths is { } paths)
        {
            foreach ((Actor actor, string id) in result.PlacedActors())
                if (paths.TryGetValue(id, out MoverPath? path))
                {
                    if (actor is not Mover mover) throw new SvMapFormatException(MoverPathsDoc.RelativePath, $"{id} is not a mover");
                    mover.Path = path;
                }
            var placed = new HashSet<string>(AsciiCaseComparer.Instance);
            foreach ((_, string id) in result.PlacedActors()) placed.Add(id);
            foreach (string id in paths.Keys)
                if (!placed.Contains(id))
                    throw new SvMapFormatException(MoverPathsDoc.RelativePath, $"Unknown mover {id}");
        }
        world.Level.SetService(map.Match is { IsEmpty: false } match ? new LevelMatchRules(match, result.PlacedActors()) : null);
        if (map.Movers is { Count: > 0 } movers)
        {
            foreach ((Actor actor, string id) in result.PlacedActors())
            {
                if (actor is Mover mover && movers.TryGetValue(id, out MoverLegs? legs))
                {
                    mover.Legs = legs;
                }
            }
        }

        if (ownLoad) { world.Level.EndLoad(); result.AttachStartupBases(); }
        return result;
    }

    /// <inheritdoc cref="Load(Level, GameplayDoc, ClassTable)"/>
    public MapLoadResult Load(Level level, GameplayDoc gameplay) => Load(level, gameplay, null);

    /// <summary>
    /// Spawns the actors of <paramref name="gameplay"/> into <paramref name="level"/>, which must not have ticked. If
    /// the caller already began the load, for example to add game actors first, it must end it and then call
    /// <see cref="MapLoadResult.AttachStartupBases"/>. Otherwise this does both.
    /// </summary>
    public MapLoadResult Load(Level level, GameplayDoc gameplay, ClassTable? classes)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(gameplay);
        bool ownLoad = !level.IsLoading;
        if (ownLoad)
        {
            level.BeginLoad();
        }

        if (!ReferenceEquals(_plansTable, classes) || _plans is null)
        {
            _plans = classes is null ? new PlanSet() : s_plans.GetOrCreateValue(Registry).GetOrCreateValue(classes);
            _plansTable = classes;
        }

        IReadOnlyList<ActorRecord> records = gameplay.AllActors;
        var actors = new Actor?[records.Count];
        var recordById = new Dictionary<int, ActorRecord>(records.Count);
        var report = new LoadReport();

        // LevelInfo: the level owns it, the map record sets its properties.
        LevelInfo info = level.Info;
        actors[0] = info;
        recordById[info.ActorId] = gameplay.LevelInfo;
        report.Use(gameplay.LevelInfo.Class, info, MapClassKind.LevelInfo);
        ApplyClassDefaultsTo(info, gameplay.LevelInfo.Class, classes, report,
            () => info.GetUcClass().Create() as Actor ?? (Actor)Activator.CreateInstance(info.GetType())!);
        info.Tag = new Name(gameplay.LevelInfo.Tag);
        ApplyValues(info, gameplay.LevelInfo, report);

        for (int i = 1; i < records.Count; i++)
        {
            ActorRecord record = records[i];
            MapClassKind kind;
            if (Registry.TryCreate(record.Class, out Actor? created))
            {
                kind = Registry.IsGenerated(record.Class) ? MapClassKind.Generated : MapClassKind.Registered;
            }
            else
            {
                created = new UnportedActor { ClassPath = record.Class, Record = record, ClassDefaults = classes?.DefaultsOf(record.Class) };
                kind = MapClassKind.Marker;
            }

            Actor actor = created!;
            report.Use(record.Class, actor, kind);
            string path = record.Class;
            ApplyClassDefaultsTo(actor, path, classes, report, kind == MapClassKind.Marker
                ? static () => new UnportedActor()
                : () => Registry.TryCreate(path, out Actor? fresh) ? fresh! : throw new InvalidOperationException(path));
            actor.Tag = new Name(record.Tag);
            ApplyValues(actor, record, report);
            Actor? spawned = level.SpawnActor(actor, actor.Location, actor.Rotation);
            if (spawned is null)
            {
                report.FailedSpawns++;
                continue;
            }

            actors[i] = spawned;
            recordById[spawned.ActorId] = record;
        }

        Actor? Resolve(ActorRef r) => r.Target is { } target ? actors[target.Index] : null;
        for (int i = 0; i < records.Count; i++)
        {
            if (actors[i] is { } actor)
            {
                ActorRecord record = records[i];
                _applier.Apply(actor, actor.GetUcClass(), record.Props, PropApplier.Pass.References, Resolve,
                    (prop, reason) => report.Unapplied(record.Class, prop, reason), s_loaderProps.Contains);
                ApplyLoadedBaseOwnerLevel(actor, record, Resolve, info, report);
            }
        }

        var result = new MapLoadResult(level, gameplay, actors, recordById, report);
        if (ownLoad)
        {
            level.EndLoad();
            result.AttachStartupBases();
        }

        return result;
    }

    private void ApplyValues(Actor actor, ActorRecord record, LoadReport report)
    {
        string cls = record.Class;
        _applier.Apply(actor, actor.GetUcClass(), record.Props, PropApplier.Pass.Values, null,
            (prop, reason) => report.Unapplied(cls, prop, reason), s_loaderProps.Contains);
    }

    /// <summary>Base and Owner as serialized data (no events); Level must name the LevelInfo.</summary>
    private static void ApplyLoadedBaseOwnerLevel(Actor actor, ActorRecord record, Func<ActorRef, Actor?> resolve, LevelInfo info, LoadReport report)
    {
        if (record.Props.TryGetValue("Owner", out PropValue owner) && LoadedRef(owner, resolve, record.Class, "Owner", report, out Actor? o))
        {
            actor.SetLoadedOwner(o);
        }

        if (record.Props.TryGetValue("Base", out PropValue b) && LoadedRef(b, resolve, record.Class, "Base", report, out Actor? newBase) &&
            !actor.SetLoadedBase(newBase))
        {
            report.Unapplied(record.Class, "Base", UnappliedReason.TypeMismatch);
        }

        if (record.Props.TryGetValue("Level", out PropValue level) &&
            (!LoadedRef(level, resolve, record.Class, "Level", report, out Actor? l) || !ReferenceEquals(l, info)))
        {
            report.Unapplied(record.Class, "Level", UnappliedReason.WrongActorClass);
        }
    }

    private static bool LoadedRef(PropValue value, Func<ActorRef, Actor?> resolve, string cls, string prop, LoadReport report, out Actor? actor)
    {
        actor = null;
        switch (value.Kind)
        {
            case PropKind.Null:
                return true;
            case PropKind.Actor:
                actor = resolve(value.AsActor());
                if (actor is null)
                {
                    report.Unapplied(cls, prop, UnappliedReason.MissingActor);
                }

                return true;
            case PropKind.Asset:
                report.Unapplied(cls, prop, UnappliedReason.RenderOnlyActor);
                return true;
            default:
                report.Unapplied(cls, prop, UnappliedReason.TypeMismatch);
                return false;
        }
    }

    // ---- class defaults ------------------------------------------------------------------------------------

    /// <summary>True for a class default the loader never copies (identity, placement, engine bookkeeping).</summary>
    internal static bool SkipsDefault(string prop) => s_skipDefaults.Contains(prop);

    private void ApplyClassDefaultsTo(Actor actor, string classPath, ClassTable? classes, LoadReport report, Func<Actor> create)
    {
        if (!ApplyClassDefaults || classes?.DefaultsOf(classPath) is not { } defaults)
        {
            return;
        }

        ClassDefaultsPlan plan = PlanFor(classPath, actor.GetType(), defaults, create);
        report.Plan(classPath, plan);
        foreach (DefaultChange change in plan.Changes)
        {
            if (change.Value is PropValue value)
            {
                _applier.ApplyOne(actor, change.Member, change.Prop, value, static _ => null, static (_, _) => { });
            }
            else
            {
                PropApplier.Reset(actor, change.Member);
            }
        }
    }

    /// <summary>
    /// The table values that differ from a new object made by <paramref name="create"/>, including properties the table
    /// leaves at zero. Object references are left alone because class defaults never name map actors.
    /// </summary>
    private ClassDefaultsPlan PlanFor(string classPath, Type type, PropBag defaults, Func<Actor> create)
    {
        if (_plans!.TryGetValue((classPath, type), out ClassDefaultsPlan? cached))
        {
            return cached;
        }

        Actor pristine = create();
        PropApplier.TypeMembers members = _applier.MembersOf(type, pristine.GetUcClass());
        var changes = new List<DefaultChange>();
        var unapplied = new List<string>();
        foreach (KeyValuePair<string, PropValue> d in defaults)
        {
            if (s_skipDefaults.Contains(d.Key))
            {
                continue;
            }

            if (!members.ByName.TryGetValue(d.Key, out PropApplier.Member? m))
            {
                unapplied.Add(d.Key);
                continue;
            }

            if (m.HoldsActors || m.HoldsObjects)
            {
                continue;
            }

            object? current = m.Get(pristine);
            if (!_applier.TryPreview(m, current, d.Value, out object? converted))
            {
                unapplied.Add(d.Key);
                continue;
            }

            if (!PropApplier.ValueEquals(current, converted))
            {
                changes.Add(new DefaultChange(d.Key, m, d.Value));
            }
        }

        foreach (KeyValuePair<UcPropertyInfo, PropApplier.Member> p in members.ScriptMembers)
        {
            string name = p.Key.Name;
            if (s_skipDefaults.Contains(name) || defaults.Contains(name) || p.Value.HoldsActors || p.Value.HoldsObjects)
            {
                continue;
            }

            if (!PropApplier.IsZero(p.Value.Get(pristine), p.Value.Type))
            {
                changes.Add(new DefaultChange(name, p.Value, null));
            }
        }

        // Another loader may have built the same plan meanwhile; both are equal, the first one stays.
        return _plans.GetOrAdd((classPath, type), new ClassDefaultsPlan(changes, unapplied));
    }

    /// <summary>The class default plans of one registry and class table, by class path and C# type.</summary>
    private sealed class PlanSet : ConcurrentDictionary<(string Class, Type Type), ClassDefaultsPlan>
    {
    }

    internal sealed record DefaultChange(string Prop, PropApplier.Member Member, PropValue? Value);

    internal sealed record ClassDefaultsPlan(List<DefaultChange> Changes, List<string> Unapplied);

    /// <summary>Counters filled while loading; turned into the result's reports.</summary>
    internal sealed class LoadReport
    {
        public readonly SortedDictionary<string, ClassUse> Classes = new(StringComparer.Ordinal);
        public readonly SortedDictionary<(string Class, string Prop, UnappliedReason Reason), int> Props = new(PropKeyOrder.Instance);
        public int FailedSpawns;

        public void Use(string cls, Actor actor, MapClassKind kind)
        {
            if (!Classes.TryGetValue(cls, out ClassUse? use))
            {
                use = new ClassUse(actor.GetType(), kind);
                Classes[cls] = use;
            }

            use.Count++;
        }

        public void Plan(string cls, ClassDefaultsPlan plan)
        {
            if (Classes.TryGetValue(cls, out ClassUse? use))
            {
                use.Plan ??= plan;
            }
        }

        public void Unapplied(string cls, string prop, UnappliedReason reason)
        {
            var key = (cls, prop, reason);
            Props[key] = Props.GetValueOrDefault(key) + 1;
        }
    }

    /// <summary>Report order: class and prop by ordinal, then reason.</summary>
    private sealed class PropKeyOrder : IComparer<(string Class, string Prop, UnappliedReason Reason)>
    {
        public static readonly PropKeyOrder Instance = new();

        public int Compare((string Class, string Prop, UnappliedReason Reason) x, (string Class, string Prop, UnappliedReason Reason) y)
        {
            int c = string.CompareOrdinal(x.Class, y.Class);
            if (c == 0)
            {
                c = string.CompareOrdinal(x.Prop, y.Prop);
            }

            return c != 0 ? c : x.Reason.CompareTo(y.Reason);
        }
    }

    internal sealed class ClassUse
    {
        public ClassUse(Type type, MapClassKind kind)
        {
            Type = type;
            Kind = kind;
        }

        public Type Type { get; }

        public MapClassKind Kind { get; }

        public int Count { get; set; }

        public ClassDefaultsPlan? Plan { get; set; }
    }
}

/// <summary>How the actors of one class were created.</summary>
public enum MapClassKind : byte
{
    /// <summary>The level's own LevelInfo.</summary>
    LevelInfo,

    /// <summary>The generated class of a package registered with <see cref="ActorClassRegistry.RegisterPackage"/>.</summary>
    Generated,

    /// <summary>A class registered explicitly (<see cref="ActorClassRegistry.Register{T}"/>).</summary>
    Registered,

    /// <summary>An <see cref="UnportedActor"/> marker: no C# class.</summary>
    Marker,
}

/// <summary>One class a map uses and how much of its class table applied.</summary>
/// <param name="ClassPath">The original <c>Package.Class</c>.</param>
/// <param name="Count">Actors of the class.</param>
/// <param name="CSharpType">The C# class created.</param>
/// <param name="Kind">Generated, explicitly registered, marker, or the LevelInfo.</param>
/// <param name="HasPortedCode">True when the C# class has ported functions (<c>[Uc]</c> members).</param>
/// <param name="DefaultsApplied">Class table values that differed from the C# class's own defaults and were
/// applied.</param>
/// <param name="DefaultsUnapplied">Class table values with no member in the C# class, or that did not fit it.</param>
public sealed record MapClassReport(string ClassPath, int Count, Type CSharpType, MapClassKind Kind, bool HasPortedCode,
    IReadOnlyList<string> DefaultsApplied, IReadOnlyList<string> DefaultsUnapplied);

/// <summary>A prop that was not (or not fully) applied: class, prop, why, and how many actors.</summary>
public sealed record UnappliedProp(string ClassPath, string Prop, UnappliedReason Reason, int Count);

/// <summary>What <see cref="MapLoader"/> created: the actor of every record, and what it could not port.</summary>
public sealed class MapLoadResult
{
    private readonly Actor?[] _actors;
    private readonly Dictionary<int, ActorRecord> _recordById;
    private bool _attached;

    internal MapLoadResult(Level level, GameplayDoc gameplay, Actor?[] actors, Dictionary<int, ActorRecord> recordById,
        MapLoader.LoadReport report)
    {
        Level = level;
        Gameplay = gameplay;
        _actors = actors;
        _recordById = recordById;
        FailedSpawns = report.FailedSpawns;

        var classes = new List<MapClassReport>();
        var unknown = new List<KeyValuePair<string, int>>();
        int known = 0;
        int unknownCount = 0;
        foreach (KeyValuePair<string, MapLoader.ClassUse> c in report.Classes)
        {
            MapLoader.ClassUse use = c.Value;
            var applied = new List<string>();
            foreach (var change in use.Plan?.Changes ?? [])
            {
                applied.Add(change.Prop);
            }

            classes.Add(new MapClassReport(c.Key, use.Count, use.Type, use.Kind, HasPortedCode(use.Type), applied,
                (IReadOnlyList<string>?)use.Plan?.Unapplied ?? Array.Empty<string>()));
            switch (use.Kind)
            {
                case MapClassKind.Marker:
                    unknown.Add(new KeyValuePair<string, int>(c.Key, use.Count));
                    unknownCount += use.Count;
                    break;
                case MapClassKind.Generated:
                case MapClassKind.Registered:
                    known += use.Count;
                    break;
            }
        }

        Classes = classes;
        UnknownClasses = unknown;
        UnknownCount = unknownCount;
        KnownCount = known;

        var details = new List<UnappliedProp>();
        var byProp = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (KeyValuePair<(string Class, string Prop, UnappliedReason Reason), int> p in report.Props)
        {
            details.Add(new UnappliedProp(p.Key.Class, p.Key.Prop, p.Key.Reason, p.Value));
            string key = $"{p.Key.Class}.{p.Key.Prop}";
            byProp[key] = byProp.GetValueOrDefault(key) + p.Value;
        }

        Unapplied = details;
        UnappliedProps = new List<KeyValuePair<string, int>>(byProp);
    }

    public Level Level { get; }

    public GameplayDoc Gameplay { get; }

    /// <summary>The actor of each record by <see cref="ActorRecord.Index"/> (0 is the LevelInfo); null when its spawn failed.</summary>
    public IReadOnlyList<Actor?> Actors => _actors;

    /// <summary>Placed actors (LevelInfo excluded) created from a generated or registered C# class.</summary>
    public int KnownCount { get; }

    /// <summary>Placed actors created as <see cref="UnportedActor"/> markers.</summary>
    public int UnknownCount { get; }

    /// <summary>Classes with no C# class (created as markers) and how many placed actors use each, by class path.</summary>
    public IReadOnlyList<KeyValuePair<string, int>> UnknownClasses { get; }

    /// <summary>Every class the map uses, by class path: the C# class created and what of the class table applied.</summary>
    public IReadOnlyList<MapClassReport> Classes { get; }

    /// <summary>
    /// Props with no matching member, that did not fit, or that lost a reference, as <c>Package.Class.Prop</c> with the
    /// number of actors affected.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, int>> UnappliedProps { get; }

    /// <summary><see cref="UnappliedProps"/> with the reason, by class, prop and reason.</summary>
    public IReadOnlyList<UnappliedProp> Unapplied { get; }

    /// <summary>Records whose spawn returned null.</summary>
    public int FailedSpawns { get; }

    /// <summary>Actors based by <see cref="AttachStartupBases"/>: the actor, its AttachTag and the base found (null when none was).</summary>
    public IReadOnlyList<(Actor Actor, Name AttachTag, Actor? Base)> AttachTagBases { get; private set; } = [];

    /// <summary>The actor created for <paramref name="id"/> (ignoring ASCII case), or null.</summary>
    public Actor? FindActor(string id) => Gameplay.FindActor(id) is { } record ? _actors[record.Index] : null;

    /// <summary>Every placed actor that spawned, with its map id, in level order (the LevelInfo first).</summary>
    public IEnumerable<(Actor Actor, string Id)> PlacedActors()
    {
        IReadOnlyList<ActorRecord> records = Gameplay.AllActors;
        for (int i = 0; i < records.Count; i++)
        {
            if (_actors[i] is { } actor)
            {
                yield return (actor, records[i].Id);
            }
        }
    }

    /// <summary>The actor created for <paramref name="record"/>, or null.</summary>
    public Actor? ActorOf(ActorRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return (uint)record.Index < (uint)_actors.Length ? _actors[record.Index] : null;
    }

    /// <summary>The map record an actor was created from, or null for actors the map did not place.</summary>
    public ActorRecord? RecordOf(Actor actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return _recordById.TryGetValue(actor.ActorId, out ActorRecord? record) && ReferenceEquals(_actors[record.Index], actor) ? record : null;
    }

    /// <summary>The actor a reference names, or null when it is None, dangling or failed to spawn.</summary>
    public Actor? Resolve(ActorRef? reference) => reference?.Target is { } record ? _actors[record.Index] : null;

    /// <summary>
    /// The UE2 load-time AttachTag rule: bases each actor with an AttachTag on the first actor in level order with that
    /// tag or name, without a BaseChange notification. Runs once, after the begin-play passes. The loader calls it when
    /// it owns the load.
    /// </summary>
    [OpenScct.Provenance.Provenance(OpenScct.Provenance.ProvenanceKind.Estimated,
        "UE2 map load 'find bases' pass after SetInitialState: AttachTag matches Tag or object name, SetBase without notify")]
    public void AttachStartupBases()
    {
        if (_attached)
        {
            return;
        }

        _attached = true;
        var based = new List<(Actor, Name, Actor?)>();
        IReadOnlyList<Actor> all = Level.Actors;
        for (int i = 0; i < all.Count; i++)
        {
            Actor actor = all[i];
            if (actor.bDeleteMe || actor.AttachTag.IsNone)
            {
                continue;
            }

            string attachTag = actor.AttachTag.ToString();
            Actor? target = null;
            for (int j = 0; j < all.Count && target is null; j++)
            {
                Actor candidate = all[j];
                if (!candidate.bDeleteMe &&
                    (candidate.Tag == actor.AttachTag || (RecordOf(candidate) is { } r && AsciiCaseComparer.AreEqual(r.Id, attachTag))))
                {
                    target = candidate;
                }
            }

            if (target is not null)
            {
                actor.SetBase(target, bNotifyActor: false);
            }

            based.Add((actor, actor.AttachTag, target));
        }

        AttachTagBases = based;
    }

    /// <summary>
    /// Actors the UE2 load bases on what is under them: <c>bShouldBaseAtStartup</c> with <c>bCollideWorld</c>, physics
    /// None or Rotating, and no AttachTag. Pass them to <see cref="FindStartupBases"/> with a trace.
    /// </summary>
    public List<Actor> StartupBaseCandidates()
    {
        var list = new List<Actor>();
        foreach (Actor? a in _actors)
        {
            if (a is { bDeleteMe: false } actor && actor.AttachTag.IsNone && actor.bCollideWorld && actor.bShouldBaseAtStartup &&
                actor.Physics is EPhysics.PHYS_None or EPhysics.PHYS_Rotating)
            {
                list.Add(actor);
            }
        }

        return list;
    }

    /// <summary>
    /// Runs the UE2 load-time floor search on <see cref="StartupBaseCandidates"/>. <paramref name="findBase"/> returns
    /// what is under the actor: UE2 traces 8 uu down with the actor's cylinder. Notifies. Returns how many got a base.
    /// </summary>
    [OpenScct.Provenance.Provenance(OpenScct.Provenance.ProvenanceKind.Estimated,
        "UE2 map load 'find bases' pass: bCollideWorld, bShouldBaseAtStartup, PHYS_None or PHYS_Rotating -> FindBase")]
    public int FindStartupBases(Func<Actor, Actor?> findBase)
    {
        ArgumentNullException.ThrowIfNull(findBase);
        int count = 0;
        foreach (Actor actor in StartupBaseCandidates())
        {
            Actor? found = findBase(actor);
            if (!ReferenceEquals(found, actor.Base))
            {
                actor.SetBase(found);
            }

            if (found is not null)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Whether a type declares ported code, by type: the reflection depends only on the type.</summary>
    private static readonly ConcurrentDictionary<Type, bool> s_portedCode = new();

    private static bool HasPortedCode(Type type) => s_portedCode.GetOrAdd(type, FindPortedCode);

    private static bool FindPortedCode(Type type)
    {
        const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly;
        foreach (System.Reflection.MemberInfo m in type.GetMembers(Flags))
        {
            if (m.IsDefined(typeof(OpenScct.Provenance.UcAttribute), false))
            {
                return true;
            }
        }

        foreach (Type nested in type.GetNestedTypes(Flags))
        {
            if (nested.IsDefined(typeof(OpenScct.Provenance.UcAttribute), false))
            {
                return true;
            }
        }

        return false;
    }
}
