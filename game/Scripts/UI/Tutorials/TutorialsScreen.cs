using System;
using Godot;
using OpenScct.Game.GameFlow;
using OpenScct.Provenance;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>
/// Tutorials (GUI.Tutorials_Page; spec/game/tutorials.md, docs/MENUS.md "Tutorials"): View HUD, Tips, Gadget Details,
/// Spy Tutorial Maps, Mercenary Tutorial Maps and Visit a Map, with a line of the player's progress (ours).
/// </summary>
public partial class TutorialsScreen : MenuPage
{
    public const string Section = "Tutorials_Page";

    protected override bool CenterBodyVertically => true;
    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    /// <summary>The main menu's Tutorials button (Menu_Multi's Tutorials).</summary>
    public static Button MenuButton(Node from) =>
        UiStyle.MenuButton(TutorialText.Caption(Section, "TitlePage", "Tutorials"), () => Show(from.GetTree()), "Tutorials");

    public static TutorialsScreen Show(SceneTree tree) => FrontEnd.Show(tree, new TutorialsScreen());

    [PortOf("uc:GUI.Tutorials_Page:ButtonClick", Spec = "spec/game/tutorials.md#rules")]
    public override void _Ready()
    {
        Name = "Tutorials";
        // Menu_Multi.InitComponent turns the in-game help off; the menus here open from it, so it is off again.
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
