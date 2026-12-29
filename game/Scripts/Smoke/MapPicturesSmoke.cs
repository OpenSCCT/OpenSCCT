using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=map-pictures</c> (windowed, docs/SCDA-MAPS.md): draws maps from given places, without a match, a player
/// or a HUD, and saves the pictures in the folder <c>SVM_PLAY_SHOTS</c> names. <c>SVM_PICTURES</c> names a text file with
/// one view a line: map folder, picture name, X, Y, Z (uu), yaw and pitch (degrees), split by tabs.
/// <c>SVM_PICTURES_SIZE</c> is the size (1280x720) and <c>SVM_PICTURES_FRAMES</c> how long each view settles (30).
/// </summary>
public sealed class MapPicturesSmoke : SmokeTest
{
    public const string TestName = "map-pictures";

    private readonly List<IGrouping<string, (string Name, MenuFlight View)>> _maps = [];
    private MenuFlythroughMap? _map;
    private Vector2I _size = new(1280, 720);
    private int _index, _view, _frame, _settle = 30, _saved;
    private string? _folder;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_folder is null)
        {
            if (DisplayServer.GetName() == "headless") return SmokeResult.Fail("needs a window");
            if (Setting("SVM_PICTURES") is not { } list || Setting("SVM_PLAY_SHOTS") is not { } folder)
            {
                return SmokeResult.Fail("SVM_PICTURES and SVM_PLAY_SHOTS are not set");
            }

            _folder = folder;
            Directory.CreateDirectory(folder);
            _maps.AddRange(File.ReadLines(list).Where(l => l.Length > 0).Select(l => l.Split('\t'))
                .Select(p => (Map: p[0], View: (p[1], View(p)))).GroupBy(p => p.Map, p => p.View));
            if (Setting("SVM_PICTURES_SIZE")?.Split('x') is [var w, var h]) _size = new(Whole(w), Whole(h));
            if (Setting("SVM_PICTURES_FRAMES") is { } frames) _settle = Whole(frames);
        }

        if (_index >= _maps.Count) return _saved > 0 ? SmokeResult.Pass($"{_saved} pictures of {_maps.Count} maps") : SmokeResult.Fail("no views");
        var views = _maps[_index].ToList();
        if (_map is null)
        {
            string folder = _maps[_index].Key;
            _map = new MenuFlythroughMap(context.Tree.Root, Path.GetFileName(folder.TrimEnd('/', '\\')), folder, [.. views.Take(8).Select(v => v.View)]);
            (_view, _frame) = (0, 0);
        }

        if (!_map.Ready)
        {
            _map.Step();
            return SmokeResult.Running;
        }

        _map.Resize(_size);
        if (_frame <= _settle)
        {
            _map.Place(views[_view].View, 0f, 1.0 / 60.0, cut: _frame++ == 0);
            return SmokeResult.Running;
        }

        using (Image picture = _map.Texture!.GetImage())
        {
            if (picture.SavePng(Path.Combine(_folder, _map.Id + "-" + views[_view].Name + ".png")) != Error.Ok) return SmokeResult.Fail("a picture could not be saved");
        }

        _saved++;
        _frame = 0;
        if (++_view < views.Count) return SmokeResult.Running;
        _map.Dispose();
        _map = null;
        _index++;
        return SmokeResult.Running;
    }

    private static MenuFlight View(string[] p)
    {
        var at = new FVector(Number(p[2]), Number(p[3]), Number(p[4]));
        return new MenuFlight(at, at, Number(p[5]), 0f, Number(p[6]), 0f, 1f);
    }

    private static string? Setting(string name) => System.Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;

    private static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);

    private static int Whole(string text) => int.Parse(text, CultureInfo.InvariantCulture);
}
