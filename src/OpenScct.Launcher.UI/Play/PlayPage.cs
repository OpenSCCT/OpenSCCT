using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using OpenScct.Launcher.Shell;

namespace OpenScct.Launcher.UI.Play;

/// <summary>The blades side by side. The chosen one is wide, and the widths slide when another is chosen.</summary>
internal sealed class PlayPage : Panel
{
    private const double Gap = 4;
    private readonly List<BladeView> _blades = new();
    private readonly Action<LauncherProduct> _pick;
    private readonly Action _flipFilm;
    private readonly Tween _slide;
    private double[] _from = [], _to = [], _now = [];
    private LauncherProduct? _selected;
    private bool _playing;

    public PlayPage(Action<LauncherProduct> pick, Action flipFilm)
    {
        Background = Look.Ink;
        ClipToBounds = true;
        _flipFilm = flipFilm;
        _pick = product =>
        {
            pick(product);
            BladeView? blade = _blades.Find(b => b.Product == product);
            if (blade is not null && _selected == product) blade.FocusMain();
        };
        _slide = new Tween(this, 1, 300, part =>
        {
            for (int i = 0; i < _now.Length; i++) _now[i] = _from[i] + (_to[i] - _from[i]) * part;
            InvalidateMeasure();
        });
    }

    /// <summary>Whether the film moves now. The button shows the player's choice, which may differ.</summary>
    public void ShowFilm(bool playing, bool chosen)
    {
        _playing = playing;
        foreach (BladeView blade in _blades)
        {
            blade.FilmPlaying = playing;
            blade.ShowFilmButton(chosen);
        }
    }

    public void Show(LauncherState state)
    {
        IReadOnlyList<BladeState> wanted = state.Blades;
        bool changed = wanted.Count != _blades.Count || wanted.Where((b, i) => _blades[i].Product != b.Product).Any();
        if (changed)
        {
            Dictionary<LauncherProduct, BladeView> old = _blades.ToDictionary(b => b.Product);
            _blades.Clear();
            Children.Clear();
            foreach (BladeState blade in wanted)
            {
                BladeView view = old.GetValueOrDefault(blade.Product) ?? new BladeView(blade, _pick, blade.Product == LauncherProduct.Game ? _flipFilm : null);
                _blades.Add(view);
                Children.Add(view);
            }
        }

        int open = Math.Max(0, wanted.ToList().FindIndex(b => b.Product == state.Selected));
        for (int i = 0; i < _blades.Count; i++)
        {
            _blades[i].Show(wanted[i], i == open, wanted.Count - 1, i < open, _playing);
            _blades[i].Seam = i < _blades.Count - 1;
        }

        if (changed || _selected != state.Selected)
        {
            _selected = state.Selected;
            double[] target = new double[_blades.Count];
            if (target.Length > 0) target[open] = 1;
            _from = changed ? target : (double[])_now.Clone();
            _now = (double[])_from.Clone();
            _to = target;
            // The same tween runs every slide from 0 to 1.
            _slide.To(0, true);
            _now = (double[])_from.Clone();
            _slide.To(1, changed);
        }

        InvalidateMeasure();
    }

    public void FocusMain() => _blades.Find(b => b.Product == _selected)?.FocusMain();

    private double[] Widths(Size size)
    {
        int count = _blades.Count;
        if (count == 0) return [];
        double free = size.Width - Gap * (count - 1);
        double closed = count switch { 1 => 0, 2 => 190, 3 => 136, 4 => 106, _ => 94 };
        // The open blade needs room for its buttons before the closed ones get their full width.
        if (count > 1) closed = Math.Floor(Math.Min(closed, Math.Max(64, (free - (free < 860 ? 420 : 640)) / (count - 1))));
        double open = free - closed * (count - 1);
        foreach (BladeView blade in _blades) blade.Fit(open, size.Height);
        double[] widths = new double[count];
        for (int i = 0; i < count; i++) widths[i] = closed + (open - closed) * _now[i];
        return widths;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double[] widths = Widths(availableSize);
        for (int i = 0; i < widths.Length; i++) _blades[i].Measure(new Size(widths[i], availableSize.Height));
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double[] widths = Widths(finalSize);
        double x = 0;
        for (int i = 0; i < widths.Length; i++)
        {
            _blades[i].Slide = _now[i];
            _blades[i].Arrange(new Rect(x, 0, widths[i], finalSize.Height));
            x += widths[i] + Gap;
        }

        return finalSize;
    }
}
