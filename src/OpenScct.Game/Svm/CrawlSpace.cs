using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Movement;
using OpenScct.Provenance;

namespace OpenScct.Game.Svm;

/// <summary>
/// Svm.CrawlSpace, an OpenSCCT-native map actor (docs/CRAWLSPACES.md): a low space a crouched, unarmed spy can crawl
/// through. The actor stands on the space's floor, in the middle, and the space runs along its yaw. It has no mesh and
/// no collision: it only says where the map lets spies crawl (<see cref="Crawling"/>).
/// </summary>
public sealed partial class CrawlSpace : Actor
{
    /// <summary>uu along the actor's forward axis, from mouth to mouth.</summary>
    public float Length = 256f;

    /// <summary>uu across.</summary>
    public float Width = 128f;

    /// <summary>uu from the floor to the ceiling.</summary>
    public float Height = 80f;

    /// <summary>
    /// The map lets spies crawl into every low opening, as Double Agent does. An actor that says so marks no space of its own.
    /// </summary>
    public bool bAnywhere;

    private FVector _axis = new(1f, 0f, 0f);

    protected override void SetDefaults()
    {
        base.SetDefaults();
        bHidden = true;
        DrawType = EDrawType.DT_None;
        bNoDelete = true;
        // Every machine reads the space from the map, and nothing about it changes in play.
        RemoteRole = ENetRole.ROLE_None;
        bCollideActors = false;
        bBlockActors = false;
        bBlockPlayers = false;
        bBlockZeroExtentTraces = false;
        bBlockNonZeroExtentTraces = false;
        bBlockCamera = false;
    }

    protected override void PostBeginPlay()
    {
        base.PostBeginPlay();
        _axis = new FRotator(0, Rotation.Yaw, 0).Vector();
        if (bAnywhere)
        {
            CrawlField.Install(XLevel).Anywhere = true;
        }
        else if (Valid)
        {
            CrawlField.Install(XLevel).Add(this);
        }
    }

    /// <summary>Big enough for the crawling body. Anything smaller is left out of the level.</summary>
    public bool Valid => Length >= 32f && Width >= 2f * AiBodyRadius && Height >= 2f * Crawling.HalfHeight;

    private const float AiBodyRadius = 35f;

    /// <summary>The direction the space runs in (flat, unit length).</summary>
    public FVector Axis => _axis;

    /// <summary>The floor point <paramref name="along"/> uu from the middle, on the centre line.</summary>
    public FVector At(float along) => Location + _axis * along;

    /// <summary>A floor point in the space's own frame: along the axis, across it, and above the floor.</summary>
    public FVector Local(FVector point)
    {
        FVector d = point - Location;
        return new FVector(d | _axis, _axis.X * d.Y - _axis.Y * d.X, d.Z);
    }

    /// <summary>
    /// The feet at <paramref name="feet"/> are between the mouths and the side walls. The floor may lie a step
    /// above or below the actor's.
    /// </summary>
    public bool Contains(FVector feet)
    {
        FVector l = Local(feet);
        return MathF.Abs(l.X) <= Length * 0.5f && MathF.Abs(l.Y) <= Width * 0.5f && l.Z >= -Crawling.StepHeight && l.Z <= Height;
    }

    /// <summary>How far off the centre line the body's middle may be with the body (a box that never turns) inside the side walls.</summary>
    public float SideRoom(float radius) =>
        MathF.Max(0f, Width * 0.5f - radius * (MathF.Abs(_axis.X) + MathF.Abs(_axis.Y)) - Crawling.SideMargin);
}

/// <summary>
/// The crawlspaces of a level (a level service, installed by the first one). A level without the actor has no field,
/// so other maps never take that branch. The spaces are kept in map order, which is the same on every machine.
/// </summary>
public sealed class CrawlField
{
    private readonly List<CrawlSpace> _spaces = [];

    public IReadOnlyList<CrawlSpace> Spaces => _spaces;

    /// <summary>Spies crawl into every low opening of this map, marked or not (<see cref="CrawlSpace.bAnywhere"/>).</summary>
    public bool Anywhere { get; set; }

    public static CrawlField Install(Level level)
    {
        ArgumentNullException.ThrowIfNull(level);
        if (level.GetService<CrawlField>() is { } field) return field;
        field = new CrawlField();
        level.SetService(field);
        return field;
    }

    public void Add(CrawlSpace space)
    {
        ArgumentNullException.ThrowIfNull(space);
        if (!_spaces.Contains(space)) _spaces.Add(space);
    }

    public bool Contains(FVector feet)
    {
        for (int i = 0; i < _spaces.Count; i++)
        {
            if (_spaces[i].Contains(feet)) return true;
        }

        return false;
    }

    /// <summary>The space at <paramref name="feet"/> that runs most nearly along <paramref name="push"/>, or null when none does within 45 degrees.</summary>
    public CrawlSpace? Along(FVector feet, FVector push)
    {
        CrawlSpace? best = null;
        float most = Crawling.Aligned;
        for (int i = 0; i < _spaces.Count; i++)
        {
            CrawlSpace s = _spaces[i];
            float along = MathF.Abs(s.Axis | push);
            if (along > most && s.Contains(feet))
            {
                best = s;
                most = along;
            }
        }

        return best;
    }
}
