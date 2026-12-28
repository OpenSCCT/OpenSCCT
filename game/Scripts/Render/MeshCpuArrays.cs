using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;

namespace OpenScctGame.Render;

/// <summary>
/// Keeps the triangles of the map's surfaces on the CPU for the spy's shadow: reading them back stops the frame until the graphics card has answered.
/// </summary>
public static class MeshCpuArrays
{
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

        using Godot.Collections.Array arrays = mesh.SurfaceGetArrays(surface);
        return (arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array(), arrays[(int)Mesh.ArrayType.Index].AsInt32Array());
    }

}
