using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;

namespace OpenScctGame.Render;

/// <summary>
/// Keeps authored mesh arrays on the CPU for browser effects that clone or inspect them.
/// WebGPU cannot provide the synchronous GPU readback SurfaceGetArrays expects.
/// Desktop meshes keep using Godot's own storage. Only the triangles of the map's surfaces are kept there too, for the
/// spy's shadow: reading them back stops the frame until the graphics card has answered.
/// </summary>
public static class MeshCpuArrays
{
    private sealed record Surface(Godot.Collections.Array Arrays,
        Godot.Collections.Array<Godot.Collections.Array> BlendShapes);
    private static readonly ConditionalWeakTable<ArrayMesh, Dictionary<int, Surface>> s_meshes = new();

    private static readonly ConditionalWeakTable<ArrayMesh, Dictionary<int, (Vector3[] Vertices, int[] Indices)>> s_triangles = new();

    /// <summary>Keeps the arrays a surface was made from. They must not be changed afterwards.</summary>
    public static void KeepTriangles(ArrayMesh mesh, int surface, Vector3[] vertices, int[] indices) =>
        s_triangles.GetOrCreateValue(mesh)[surface] = (vertices, indices);

    /// <summary>A surface's positions and indices: the kept arrays, else read from the mesh.</summary>
    public static (Vector3[] Vertices, int[] Indices) Triangles(Mesh mesh, int surface)
    {
        if (mesh is ArrayMesh array && s_triangles.TryGetValue(array, out var kept) && kept.TryGetValue(surface, out var triangles))
        {
            return triangles;
        }

        using Godot.Collections.Array arrays = Get(mesh, surface);
        return (arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array(), arrays[(int)Mesh.ArrayType.Index].AsInt32Array());
    }

    /// <summary>glTF's importer retains the authored arrays before they are uploaded to WebGPU.</summary>
    public static void Remember(ImporterMesh source)
    {
        if (!OperatingSystem.IsBrowser()) return;
        ArrayMesh mesh = source.GetMesh();
        var surfaces = s_meshes.GetOrCreateValue(mesh);
        for (int s = 0; s < source.GetSurfaceCount(); s++)
        {
            var blends = new Godot.Collections.Array<Godot.Collections.Array>();
            for (int b = 0; b < source.GetBlendShapeCount(); b++) blends.Add(source.GetSurfaceBlendShapeArrays(s, b).Duplicate());
            surfaces[s] = new Surface(source.GetSurfaceArrays(s).Duplicate(), blends);
        }
    }

    public static void Add(ArrayMesh mesh, Mesh.PrimitiveType primitive, Godot.Collections.Array arrays,
        Godot.Collections.Array<Godot.Collections.Array>? blendShapes = null,
        Godot.Collections.Dictionary? lods = null, Mesh.ArrayFormat flags = 0)
    {
        int index = mesh.GetSurfaceCount();
        mesh.AddSurfaceFromArrays(primitive, arrays, blendShapes, lods, flags);
        if (OperatingSystem.IsBrowser() && mesh.GetSurfaceCount() > index)
        {
            s_meshes.GetOrCreateValue(mesh)[index] = new Surface(arrays.Duplicate(),
                blendShapes?.Duplicate() ?? new Godot.Collections.Array<Godot.Collections.Array>());
        }
    }

    public static Godot.Collections.Array Get(Mesh mesh, int surface)
    {
        if (OperatingSystem.IsBrowser())
        {
            if (mesh is PrimitiveMesh primitive) return primitive.GetMeshArrays();
            if (mesh is ArrayMesh array && s_meshes.TryGetValue(array, out var surfaces) && surfaces.TryGetValue(surface, out var data))
                return data.Arrays.Duplicate();
        }
        return mesh.SurfaceGetArrays(surface);
    }

    public static Godot.Collections.Array<Godot.Collections.Array> BlendShapes(ArrayMesh mesh, int surface)
    {
        if (OperatingSystem.IsBrowser() && s_meshes.TryGetValue(mesh, out var surfaces) && surfaces.TryGetValue(surface, out var data))
            return data.BlendShapes.Duplicate();
        return mesh.SurfaceGetBlendShapeArrays(surface);
    }
}
