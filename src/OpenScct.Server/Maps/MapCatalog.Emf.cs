using System;
using System.Collections.Generic;
using System.IO;
using OpenScct.Game.AI;

namespace OpenScct.Server;

public sealed partial class MapCatalog
{
    private readonly Dictionary<string, AiEmfView> _emfViews = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What the bots see through in EMF on <paramref name="mapName"/> (<see cref="MapEmfView"/>), read once.</summary>
    public AiEmfView GetEmfView(string mapName)
    {
        if (FindFolder(mapName) is not { } folder) return AiEmfView.Solid;
        lock (_gate)
        {
            if (_emfViews.TryGetValue(folder, out AiEmfView? known)) return known;
        }

        AiEmfView view;
        try
        {
            view = MapEmfView.Load(folder, GetSvMap(folder).Collision);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            // Without readable render files the bots see through nothing.
            view = AiEmfView.Solid;
        }

        lock (_gate)
        {
            _emfViews[folder] = view;
        }

        return view;
    }
}
