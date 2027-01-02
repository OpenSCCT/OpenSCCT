using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace OpenScct.Launcher.UI.Maps;

/// <summary>
/// Map pictures by map code. The launcher carries one for each extra map. A host can supply pictures of newer maps.
/// They are read away from the UI thread, and the ones used last stay in memory.
/// </summary>
internal sealed class MapPictures(Func<string, Stream?>? extra)
{
    private const int Kept = 120;

    /// <summary>The widest a card gets at the largest scaling. Nothing sharper is worth its memory.</summary>
    private const int Widest = 640;

    private readonly Dictionary<string, LinkedListNode<(string Code, Bitmap? Picture)>> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<(string Code, Bitmap? Picture)> _recent = new();
    private readonly Dictionary<string, Action<Bitmap?>> _waiting = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Answers at once when the picture is known, and later on the UI thread when it is not.</summary>
    public void Get(string code, Action<Bitmap?> use)
    {
        if (_known.TryGetValue(code, out LinkedListNode<(string Code, Bitmap? Picture)>? node))
        {
            _recent.Remove(node);
            _recent.AddFirst(node);
            use(node.Value.Picture);
            return;
        }

        if (_waiting.TryGetValue(code, out Action<Bitmap?>? others))
        {
            _waiting[code] = others + use;
            return;
        }

        _waiting[code] = use;
        _ = Task.Run(() =>
        {
            Bitmap? picture = Read(code);
            Dispatcher.UIThread.Post(() => Arrived(code, picture), DispatcherPriority.Background);
        });
    }

    /// <summary>Looks again for pictures that were missing, after a map was installed.</summary>
    public void Retry(string code)
    {
        if (_known.TryGetValue(code, out LinkedListNode<(string Code, Bitmap? Picture)>? node) && node.Value.Picture is null)
        {
            _recent.Remove(node);
            _known.Remove(code);
        }
    }

    private void Arrived(string code, Bitmap? picture)
    {
        _known[code] = _recent.AddFirst((code, picture));
        if (_known.Count > Kept && _recent.Last is { } oldest)
        {
            // A card may still draw it, so the collector frees it when nothing does.
            _recent.RemoveLast();
            _known.Remove(oldest.Value.Code);
        }

        if (_waiting.Remove(code, out Action<Bitmap?>? use)) use(picture);
    }

    private Bitmap? Read(string code)
    {
        try
        {
            using Stream? own = Art.Open($"maps.{code.ToLowerInvariant()}.jpg");
            if (own is not null) return new Bitmap(own);
            using Stream? other = extra?.Invoke(code);
            return other is null ? null : Bitmap.DecodeToWidth(other, Widest);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}
