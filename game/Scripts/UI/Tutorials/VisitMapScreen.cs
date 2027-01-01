using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Core;
using OpenScct.Provenance;
using SteamVersusMaps = OpenScct.Maps.SteamVersusMaps;
using OpenScct.Server;
using OpenScctGame.Play.Session;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>Visit a Map (GUI.Visit_Map_Set): an installed Story map alone, with the help paths shown.</summary>
public partial class VisitMapScreen : MenuPage
{
    private const string FirstMap = SteamVersusMaps.DefaultHostMap;

    private static string? _lastMap;
    private static PlaySide _lastSide = PlaySide.Spy;
    private string? _map;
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
        ProcessLight();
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

    private void Launch()
    {
        if (_map is { } map)
        {
            TutorialPlay.Visit(GetTree(), map, _lastSide);
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
