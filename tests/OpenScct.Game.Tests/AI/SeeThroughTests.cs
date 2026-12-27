using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using OpenScct.Content;
using OpenScct.Content.Collision;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.AI;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Server;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>What the mercs' EMF shows through, and what their bullets pass, on built levels.</summary>
public sealed class SeeThroughTests
{
    private const ColliderFlags Solid = CollisionDataBuilder.WorldFlags;
    private const byte Ceiling = (byte)ESurfaceType.SURFACE_FakeCeiling;

    private static FVector V(float x, float y, float z) => AiTestKit.V(x, y, z);

    /// <summary>A merc at the origin, with sheets across his view at the given distances.</summary>
    private static (AiWorld World, PawnRig Rig) Scene(params (float X, ColliderFlags Flags, ushort Surface, float Opacity, bool Pane)[] sheets)
    {
        CollisionDataBuilder level = AiTestKit.Floor(1200f);
        var walls = new List<int>();
        foreach (var s in sheets)
        {
            ushort material = level.AddMaterial((byte)s.Surface, name: s.Pane ? "pane" : "sheet");
            walls.Add(level.AddBoxHullCollider(ColliderKind.MeshHull, null, s.Flags, V(-4f, -300f, 0f), V(4f, 300f, 300f), V(s.X, 0f, 0f), default, material));
        }

        PawnRig rig = AiTestKit.Rig(level, null, V(0f, 0f, 0f), PawnTeam.Merc, 0);
        AiWorld world = AiTestKit.World(rig, V(-200f, -200f, -10f), V(200f, 200f, 200f));
        CollisionData data = level.Build();
        var opacity = new float[data.Colliders.Length];
        Array.Fill(opacity, 1f);
        for (int i = 0; i < walls.Count; i++) opacity[walls[i]] = sheets[i].Opacity;
        world.EmfView = new AiEmfView(opacity, data.Materials.Select(m => data.GetString(m.Name) == "pane").ToArray());
        return (world, rig);
    }

    private static readonly FVector From = new(0f, 0f, 120f), To = new(900f, 0f, 120f);

    [Theory]
    [InlineData(1f, 0f)]
    [InlineData(0.99f, 0f)]
    [InlineData(0.8f, 0.2f)]
    [InlineData(0.5f, 0.5f)]
    [InlineData(0f, 1f)]
    public void EmfShowsThroughASheetByItsOpacity(float opacity, float left)
    {
        (AiWorld world, _) = Scene((400f, Solid, 0, opacity, false));
        Assert.False(world.LineOpen(From, To));
        Assert.Equal(left, world.EmfThrough(From, To), 0.001f);
    }

    [Fact]
    public void EmfStopsAtTwoCratesAndAtAWallBehindGlass()
    {
        Assert.Equal(0f, Scene((300f, Solid, 0, 0.8f, false), (500f, Solid, 0, 0.8f, false)).World.EmfThrough(From, To));
        Assert.Equal(0.5f, Scene((300f, Solid, 0, 1f, true)).World.EmfThrough(From, To), 0.001f);
        Assert.Equal(0f, Scene((300f, Solid, 0, 1f, true), (500f, Solid, 0, 1f, false)).World.EmfThrough(From, To));
        Assert.Equal(0f, Scene((300f, Solid, 0, AiEmfView.Wall, true)).World.EmfThrough(From, To));
    }

    [Fact]
    public void WithoutTheMapsPictureNothingIsSeenThrough()
    {
        (AiWorld world, _) = Scene((400f, Solid, 0, 0.2f, false));
        world.EmfView = AiEmfView.Solid;
        Assert.Equal(0f, world.EmfThrough(From, To));
    }

    [Fact]
    public void TheMapsOpacitiesFindTheirColliders()
    {
        CollisionDataBuilder level = AiTestKit.Floor(500f);
        ushort glass = level.AddMaterial(0, name: "glass");
        int crate = level.AddBoxHullCollider(ColliderKind.MeshHull, null, Solid, V(-4f, -4f, 0f), V(4f, 4f, 9f), default, default, glass);
        CollisionData bare = level.Build();
        var rows = new byte[bare.Colliders.Length * 16];
        for (int i = 0; i < bare.Colliders.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(rows.AsSpan(i * 16), CollisionData.None);
        BinaryPrimitives.WriteUInt32LittleEndian(rows.AsSpan(crate * 16), (uint)bare.Strings.Length);
        var data = new CollisionData
        {
            Strings = bare.Strings.Add("Crate1"), Vertices = bare.Vertices, Triangles = bare.Triangles, Materials = bare.Materials,
            Planes = bare.Planes, Hulls = bare.Hulls, Colliders = bare.Colliders,
            UnknownChunks = [new CollisionUnknownChunk("CSRC", 1, (uint)bare.Colliders.Length, rows)],
        };
        AiEmfView view = MapEmfView.Build(data, new Dictionary<string, float> { ["Crate1"] = 0.75f }, new HashSet<string> { "other" });
        Assert.Equal(0.25f, view.Through(new FCheckResult { Collider = crate, Material = glass }), 0.001f);
        Assert.Equal(0f, view.Through(new FCheckResult { Collider = 0, Material = 0 }));
    }

    private static bool Reaches(params (float X, ColliderFlags Flags, ushort Surface, float Opacity, bool Pane)[] sheets)
    {
        (AiWorld world, PawnRig rig) = Scene(sheets);
        return ThroughShot.Reaches(world, rig.Pawn, From, To, new List<FCheckResult>());
    }

    [Fact]
    public void BulletsPassWhatTheGameLetsThemPass()
    {
        const ColliderFlags cloth = Solid | ColliderFlags.BulletGoesThrough;
        Assert.True(Reaches((300f, cloth, 0, 1f, false)));
        Assert.True(Reaches((300f, cloth, 0, 1f, false), (500f, cloth, 0, 1f, false)));
        Assert.True(Reaches((300f, Solid, Ceiling, 1f, false)));
        Assert.False(Reaches((300f, Solid, Ceiling, 1f, false), (500f, Solid, Ceiling, 1f, false)));
        Assert.False(Reaches((300f, Solid, 0, 0.2f, false)));
        Assert.False(Reaches((300f, cloth, 0, 1f, false), (500f, Solid, 0, 1f, false)));
        // A wall behind him is where the bullets end.
        Assert.True(Reaches((300f, cloth, 0, 1f, false), (1000f, Solid, 0, 1f, false)));
    }

    [Fact]
    public void OnlyHarmlessThinThingsAreShotToPieces()
    {
        SGamePlayObject Board(Action<SGamePlayObject>? change = null)
        {
            var o = new SVitre { bCollideActors = true };
            o.bBlockPlayers = o.bBlockActors = true;
            change?.Invoke(o);
            return o;
        }

        Assert.True(ThroughShot.Breaks(Board()));
        Assert.False(ThroughShot.Breaks(Board(o => o.HitPoints = 5000)));
        Assert.False(ThroughShot.Breaks(Board(o => o.TakeDamageTypes.Add(SDamageType.SDTFlash))));
        SGamePlayObject barrel = Board(o => o.SpawnableObjects.Add(new FSpawnInfo { SpawnClass = new ClassRef("SBase.SEffectBarrelExplosion") }));
        Assert.True(ThroughShot.Forbidden(barrel));
        Assert.False(ThroughShot.Breaks(barrel));
        SGamePlayObject tank = Board(o =>
        {
            o.bCanDamageActor = true;
            o.DamageActorRange = 300;
        });
        Assert.True(ThroughShot.Forbidden(tank));
        Assert.False(ThroughShot.Forbidden(Board()));
    }

    [Fact]
    public void WillingnessAndBurstsGrowWithTheDifficulty()
    {
        AiSkill[] skills = [AiSkill.Easy, AiSkill.Normal, AiSkill.Hard, AiSkill.Expert];
        for (int i = 1; i < skills.Length; i++)
        {
            Assert.True(ThroughK.Willingness(skills[i]) > ThroughK.Willingness(skills[i - 1]));
            Assert.True(ThroughK.Bursts(skills[i]) > ThroughK.Bursts(skills[i - 1]));
        }
    }
}
