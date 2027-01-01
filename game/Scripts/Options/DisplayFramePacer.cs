using System;
using Godot;

namespace OpenScctGame.Options;

/// <summary>Keeps the frame cap on the refresh rate of the window's screen (docs/RENDERING.md, frame pacing).</summary>
public partial class DisplayFramePacer : Node
{
    public const string NodeName = "DisplayFramePacer";

    private const double RereadSeconds = 1.0;

    private double _sinceRead;

    public DisplayFramePacer()
    {
        Name = NodeName;
        ProcessMode = ProcessModeEnum.Always;
    }

    /// <summary>The settings with the cap. Null takes the current ones.</summary>
    public GameSettings? Settings { get; set; }

    /// <summary>How often a changed screen or rate applied the cap again.</summary>
    public int Changes { get; private set; }

    /// <summary>Adds a pacer under <paramref name="parent"/>, deferred because the tree may still be set up.</summary>
    public static DisplayFramePacer Attach(Node parent)
    {
        ArgumentNullException.ThrowIfNull(parent);
        if (parent.GetNodeOrNull<DisplayFramePacer>(NodeName) is { } existing)
        {
            return existing;
        }

        var pacer = new DisplayFramePacer();
        parent.CallDeferred(Node.MethodName.AddChild, pacer);
        return pacer;
    }

    public override void _Ready()
    {
        SettingsApplier.RefreshMonitor(force: true);
        Apply();
    }

    public override void _Process(double delta)
    {
        _sinceRead += delta;
        bool force = _sinceRead >= RereadSeconds;
        if (force)
        {
            _sinceRead = 0;
        }

        if (SettingsApplier.RefreshMonitor(force))
        {
            Changes++;
            GD.Print($"SVM_DISPLAY screen {SettingsApplier.MonitorScreen + 1} at {SettingsApplier.MonitorHz:F2} Hz");
            Apply();
        }
    }

    private void Apply() => SettingsApplier.ApplyFrameCap(Settings ?? SettingsStore.Current);
}
