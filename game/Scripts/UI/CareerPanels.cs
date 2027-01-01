using Godot;

namespace OpenScctGame.UI;

/// <summary>Compact dashboard cards shared by career stats and recorded matches.</summary>
internal static class CareerPanels
{
    public static void Clear(Node parent)
    {
        foreach (Node child in parent.GetChildren()) { parent.RemoveChild(child); child.QueueFree(); }
    }
}
