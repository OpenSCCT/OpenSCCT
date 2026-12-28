using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;
using OpenScct.Provenance;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>
/// Gadget Details (GUI.Tuto_Gadgets and Tuto_OneGadget): a side's eight gadgets with Switch Team; a gadget shows its
/// 64 x 64 tile of the HUD's gadget atlas (SHud Tex_All_Gadgets at the class's IconU / IconV, the gadgets in the team's
/// ClassInventory order), its explanation and its legend (format, range, duration); Next moves to the following one.
/// </summary>
public partial class GadgetDetailsScreen : MenuPage
{
    private const string ListSection = "Tuto_Gadgets";
    private const string GadgetSection = "Tuto_OneGadget";

    [Provenance(ProvenanceKind.Decoded, "GUI.Tuto_OneGadget.RefreshAll: x2 = x1 + 64, y2 = y1 + 64")]
    private const float IconSize = 64f;

    private static readonly UcClassIndex Classes = new(CorePackage.Info, EnginePackage.Info, SBasePackage.Info);
    protected override Vector2 ResponsiveReference => new(1600f, 900f);
    /// <summary>0 spies, 1 mercs.</summary>
    public int Team { get; init; }

    /// <summary>The gadget shown, or -1 for the list.</summary>
    public int Gadget { get; init; } = -1;

    public static GadgetDetailsScreen Show(SceneTree tree, int team, int gadget = -1) =>
        FrontEnd.Show(tree, new GadgetDetailsScreen { Team = team, Gadget = IsCloak(team, gadget) ? -1 : gadget });

    private static bool IsCloak(int team, int gadget) => team == 0 && gadget == OpenScct.Game.Equipment.SpyCloak.LegacyGadgetOption;

    /// <summary>The list of a side (TitleGadgetSpy / TitleGadgetMerc).</summary>
    public static IReadOnlyList<string> Titles(int team) => TutorialText.Array(ListSection, team == 0 ? "TitleGadgetSpy" : "TitleGadgetMerc");

    public override void _Ready()
    {
        Name = "GadgetDetails";
        BuildLight();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        ProcessLight();
    }

    /// <summary>The gadget's tile of the HUD's gadget atlas (TeamInfo.ClassInventory[i] IconU / IconV), or null.</summary>
    public static Texture2D? Icon(int team, int index)
    {
        if (UiStyle.Assets?.Texture("SHudTextures", "Icones_Gadgets") is not { } atlas ||
            Classes.Find(team == 0 ? "SBase.STeamAttaquant" : "SBase.STeamDefenseur")?.Create() is not STeamInfo info ||
            index < 0 || index >= info.ClassInventory.Count || Classes.Find(info.ClassInventory[index])?.Create() is not Inventory item)
        {
            return null;
        }

        return new AtlasTexture { Atlas = atlas, Region = new Rect2(item.IconU, item.IconV, IconSize, IconSize) };
    }
}
