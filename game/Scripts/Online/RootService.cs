using System;
using Godot;

namespace OpenScctGame.Online;

/// <summary>Finds the services that live on the root of the scene tree, so they outlast every page.</summary>
internal static class RootService
{
    /// <summary>The node <paramref name="name"/> on the root, made on first use.</summary>
    public static T Get<T>(SceneTree tree, string name)
        where T : Node, new()
    {
        ArgumentNullException.ThrowIfNull(tree);
        if (tree.Root.GetNodeOrNull<T>(name) is { } existing)
        {
            return existing;
        }

        var service = new T { Name = name };
        tree.Root.AddChild(service);
        return service;
    }
}
