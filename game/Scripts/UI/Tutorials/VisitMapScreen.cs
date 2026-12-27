using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Core;
using OpenScct.Provenance;
using SteamVersusMaps = OpenScct.Maps.SteamVersusMaps;
using OpenScct.Server;
using OpenScctGame.Hud;
using OpenScctGame.Play.Session;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>
/// Visit a Map (GUI.Visit_Map_Set): pick a map (the host list's maps that play Story and are installed, Aquarius first
/// selected as the page does) and a side (Switch Team, with the side's picture), then Launch: the map alone with the
/// help paths shown (the profile's in-game help on), the offline launch rules, no bots.
/// </summary>
public partial class VisitMapScreen : MenuPage
{
    private const string Section = "Visit_Map_Set";

    private const string FirstMap = SteamVersusMaps.DefaultHostMap;

    private static string? _lastMap;
    private static PlaySide _lastSide = PlaySide.Spy;
    private TextureRect? _portrait;
    private ScrollContainer? _scroll;
    private string? _map;
    private BoxContainer? _row, _sideContent;

    protected override bool CenterBodyVertically => true;
    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    public static VisitMapScreen Show(SceneTree tree) => FrontEnd.Show(tree, new VisitMapScreen());

    public override void _Ready()
    {
        Name = "VisitMap";
        BuildLight();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (_frame is not null)
        {
            ProcessLight();
            return;
        }

        Fit();
    }

    /// <summary>Fit the role card and map list in the same logical canvas as the other menu pages.</summary>
    private void Fit()
    {
        bool stacked = Math.Min(PreferredBodyWidth, AvailableBodyWidth) < 940f;
        _row!.Vertical = stacked;
        _sideContent!.Vertical = !stacked;
        _portrait!.CustomMinimumSize = stacked ? new Vector2(80f, 100f) : new Vector2(192f, 240f);
        ((Control)_sideContent.GetParent().GetParent()).CustomMinimumSize = new Vector2(stacked ? 0f : 260f, 0f);
        _scroll!.CustomMinimumSize = new Vector2(0f, Math.Clamp(LayoutSize.Y - (stacked ? 420f : 280f), 220f, 560f));
    }

    /// <summary>The maps a visit can play: the host list's maps with Story that this machine can render.</summary>
    public List<MapCatalogEntry> Visitable(MapCatalog maps)
    {
        var list = new List<MapCatalogEntry>();
        foreach (MapCatalogEntry entry in maps.GetHostMaps())
        {
            if (entry.Mode(EGameMode.GM_Multi) is { Playable: true } && TutorialPlay.CanPlay(GetTree(), entry.Id))
            {
                list.Add(entry);
            }
        }

        return list;
    }

    private void Select(string? id)
    {
        _map = id;
        _lastMap = id ?? _lastMap;

        foreach (Node node in FindChildren("Map_*", "Button", true, false))
        {
            if (node is Button b)
            {
                b.SetPressedNoSignal(id is not null && Same(b.GetMeta("map").AsString(), id));
            }
        }
    }

    /// <summary>Visit_Map_Set's Switch Team: the profile's side flips and the side's picture changes.</summary>
    [PortOf("uc:GUI.Visit_Map_Set:InternalOnKeyEvent", Spec = "spec/game/tutorials.md#rules")]
    private void SwitchTeam()
    {
        _lastSide = _lastSide == PlaySide.Spy ? PlaySide.Merc : PlaySide.Spy;
        ShowSide();
    }

    private void ShowSide()
    {
        bool merc = _lastSide == PlaySide.Merc;
        if (_portrait is not null)
        {
            // TeamInfo.MaterialOfMesh[0]: the side's picture, the equipment page's portrait here (character art: both looks).
            _portrait.Texture = UiStyle.Assets?.Texture("GUIContent", merc ? "MN_DEFperso" : "MN_ATTperso");
        }
    }

    private void Launch()
    {
        if (_map is { } map)
        {
            TutorialPlay.Visit(GetTree(), map, _lastSide);
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
