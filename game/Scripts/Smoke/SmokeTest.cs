using Godot;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

public enum SmokeState
{
    Running,
    Passed,
    Failed,
}

public readonly record struct SmokeResult(SmokeState State, string Detail)
{
    public static SmokeResult Running => new(SmokeState.Running, "");

    public static SmokeResult Pass(string detail = "") => new(SmokeState.Passed, detail);

    public static SmokeResult Fail(string reason) => new(SmokeState.Failed, reason);
}

/// <summary>What a smoke test can see while it runs.</summary>
public sealed class SmokeContext(SceneTree tree, App app)
{
    public SceneTree Tree { get; } = tree;

    public App App { get; } = app;

    /// <summary>Frames processed since the test started, counting the current one.</summary>
    public int Frame { get; internal set; }

    /// <summary>Wall-clock seconds since the test started.</summary>
    public double ElapsedSeconds { get; internal set; }
}

/// <summary>A check run with <c>-- --svm-smoke=name</c>. Step runs each frame until it passes or fails.</summary>
public abstract class SmokeTest
{
    public abstract string Name { get; }

    public abstract SmokeResult Step(SmokeContext context);

    /// <summary>Saves the window's frame under that name when <c>SVM_PLAY_SHOTS</c> names a folder (windowed runs only).</summary>
    internal static void Picture(Node? node, string name)
    {
        if (node is not null) MenuPage.Shot(node, string.Concat(name.Split(System.IO.Path.GetInvalidFileNameChars())).Replace(' ', '_'));
    }
}
