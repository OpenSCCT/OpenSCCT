using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace OpenScct.Launcher.UI.Film;

/// <summary>The flight through the maps behind the OpenSCCT blade. This version shows its still picture.</summary>
public sealed class FilmView : Control
{
    private readonly Bitmap? _still = Art.Load("flight");

    /// <summary>True while the film should move. The window decides, from the player's choice and from what else goes on.</summary>
    public bool Playing { get; set; }

    public override void Render(DrawingContext context)
    {
        if (_still is not null) Art.Cover(context, _still, new Rect(Bounds.Size));
    }
}
