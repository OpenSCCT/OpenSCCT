using Godot;

namespace OpenScctGame.UI;

/// <summary>A place number to draw on the briefing plan, at U across and V down (0..1 over the picture).</summary>
public readonly record struct BriefingMark(float U, float V, int Number);
