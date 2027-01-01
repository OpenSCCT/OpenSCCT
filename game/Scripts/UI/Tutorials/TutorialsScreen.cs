using Godot;
using OpenScct.Game.GameFlow;
using OpenScct.Provenance;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>Tutorials (GUI.Tutorials_Page; spec/game/tutorials.md). The progress line is ours.</summary>
public partial class TutorialsScreen : MenuPage
{
    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    public static TutorialsScreen Show(SceneTree tree) => FrontEnd.Show(tree, new TutorialsScreen());

    [PortOf("uc:GUI.Tutorials_Page:ButtonClick", Spec = "spec/game/tutorials.md#rules")]
    public override void _Ready()
    {
        Name = "Tutorials";
        // Menu_Multi.InitComponent turns the in-game help off. The menus here open from it. Turn it off again.
        TutorialProfile.DisplayHelpInGame = false;
        BuildLight();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (_training is not null)
        {
            ProcessLight();
            return;
        }
    }
}
