using System;

namespace OpenScctGame.Views;

/// <summary>
/// Whether a mesh node must change its mesh, None included (spec/devices/vitre.md rule 2). Godot-free.
/// </summary>
public static class MeshSwap
{
    /// <summary>True when <paramref name="actorMesh"/> (null for None) is not what the node shows.</summary>
    public static bool Changed(string? actorMesh, string? shownMesh) =>
        !string.Equals(actorMesh, shownMesh, StringComparison.OrdinalIgnoreCase);
}
