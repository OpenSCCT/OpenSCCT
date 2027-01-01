using Godot;

namespace OpenScctGame.UI;

/// <summary>Learn in the "In the light" look (docs/MENUS.md). It opens on the Training part.</summary>
public partial class TutorialsScreen
{
    private LightTraining? _training;

    private void BuildLight()
    {
        BuildCanvas(responsive: true);
        _training = new LightTraining(this, PageCanvas, team: null);
    }

    private void ProcessLight() => _training!.Process(LayoutSize);

    public override void _Input(InputEvent @event) => _training?.Input(@event);

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (_training is { } training) training.Escape(@event);
        else base._UnhandledKeyInput(@event);
    }

    public override void _ExitTree() => _training?.Release();
}
