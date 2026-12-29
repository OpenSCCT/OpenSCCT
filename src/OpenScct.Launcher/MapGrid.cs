using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using OpenScct.Maps;

namespace OpenScct.Launcher.App;

internal enum MapState { Available, Downloaded, UpdateAvailable, Unlisted }

internal enum MapActivity { None, Queued, Installing }

/// <summary>A map of the catalogue, or a downloaded map the catalogue no longer lists.</summary>
internal sealed class MapEntry
{
    public MapEntry(ContentMap? map, InstalledContent? pack, MapState state)
    {
        (Map, Pack, State) = (map, pack, state);
        Title = CleanTitle(map?.DisplayTitle ?? pack!.Code);
        Collection = CollectionOf(map?.Category ?? pack!.Id.Split('/')[0], Title, Code);
    }

    public ContentMap? Map { get; }
    public InstalledContent? Pack { get; }
    public MapState State { get; }
    public string Code => Map?.Code ?? Pack!.Code;
    public string Title { get; }
    public string Collection { get; }
    public long Size => Map?.DownloadSize() ?? 0;
    public bool CanDownload => Activity == MapActivity.None && State is MapState.Available or MapState.UpdateAvailable;

    public MapActivity Activity { get; set; }
    public double Fraction { get; set; }

    public string StatusText => Activity switch
    {
        MapActivity.Queued => "Waiting to download",
        MapActivity.Installing => "Downloading",
        _ => State switch
        {
            MapState.Downloaded => "Downloaded",
            MapState.UpdateAvailable => "Update available",
            MapState.Unlisted => "Downloaded, no longer listed",
            _ => "Not downloaded",
        },
    };

    /// <summary>Tidies the decoration and spelling that map files carry in their titles; the catalogue keeps the original.</summary>
    internal static string CleanTitle(string title)
    {
        string[] words = title.Trim('*', '[', ']', '-', ' ').Split([' ', '_'], StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
        {
            words[i] = words[i] switch
            {
                "Ump" => "UMP",
                "Ps2" => "PS2",
                "Hq" => "HQ",
                "Enh" => "Enhanced",
                _ => words[i],
            };
        }
        return words.Length == 0 ? title : string.Join(' ', words);
    }

    /// <summary>The group a player knows a map by. The catalogue files every extra PC map under "stock".</summary>
    private static string CollectionOf(string category, string title, string code) => ContentIndex.ListedCategory(category) switch
    {
        "stock" when title.StartsWith("Enhanced ", StringComparison.Ordinal) || title.EndsWith(" 3v3", StringComparison.Ordinal) => "Enhanced",
        "stock" when title.StartsWith("Phoenix's ", StringComparison.Ordinal) => "Phoenix",
        "stock" when title.StartsWith("UMP ", StringComparison.Ordinal) => "UMP",
        "stock" when title.StartsWith("Snake ", StringComparison.Ordinal) => "Snake",
        "stock" => "PC maps",
        "enhanced" => "Enhanced",
        "community" => "Community",
        "recovered" => "Recovered",
        "ports" when code.StartsWith("SCDA_", StringComparison.OrdinalIgnoreCase) => "Double Agent",
        "ports" when code.EndsWith('P') => "PlayStation 2",
        "ports" => "Other ports",
        _ => "Other",
    };
}

/// <summary>
/// Map pictures: the launcher carries one for each extra map (docs/images/launcher-maps, named by lower-case map code). A newer
/// map uses its own menu picture once it is downloaded.
/// </summary>
internal sealed class MapPictures(string svmapRoot) : IDisposable
{
    private readonly Dictionary<string, Bitmap?> _loaded = new(StringComparer.OrdinalIgnoreCase);

    public Bitmap? Get(string code)
    {
        if (_loaded.TryGetValue(code, out Bitmap? known)) return known;
        return _loaded[code] = Load(code);
    }

    private Bitmap? Load(string code)
    {
        try
        {
            using Stream? stream = typeof(MapPictures).Assembly.GetManifestResourceStream($"OpenScct.Launcher.maps.{code.ToLowerInvariant()}.jpg");
            if (stream is not null)
            {
                using var embedded = new Bitmap(stream);
                return Copy(embedded);
            }
            string file = Path.Combine(svmapRoot, code, "catalog", "images", "menu.png");
            if (!File.Exists(file)) return null;
            using var installed = new Bitmap(file);
            return Copy(installed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            return null;
        }
    }

    /// <summary>Frees the picture from its stream.</summary>
    private static Bitmap Copy(Bitmap source) =>
        source.Clone(new Rectangle(0, 0, source.Width, source.Height), System.Drawing.Imaging.PixelFormat.Format24bppRgb);

    public void Clear()
    {
        foreach (Bitmap? picture in _loaded.Values) picture?.Dispose();
        _loaded.Clear();
    }

    public void Dispose() => Clear();
}

/// <summary>A search field as tall as the buttons beside it. Its hint stays until the player types.</summary>
internal sealed class SearchField : Panel
{
    private const int SetCueBanner = 0x1501;
    private ThemePalette _palette = ThemePalette.Game;

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, string lParam);

    public SearchField(TextBox input, string hint)
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Panel;
        Cursor = Cursors.IBeam;
        input.BorderStyle = BorderStyle.None;
        // The text box's own placeholder disappears as soon as the field has the focus.
        input.HandleCreated += (_, _) => SendMessage(input.Handle, SetCueBanner, 1, hint);
        input.GotFocus += (_, _) => Invalidate();
        input.LostFocus += (_, _) => Invalidate();
        Click += (_, _) => input.Focus();
        Controls.Add(input);
        Layout += (_, _) => input.SetBounds(LogicalToDeviceUnits(12), (Height - input.Height) / 2, Math.Max(1, Width - LogicalToDeviceUnits(24)), input.Height);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public ThemePalette Palette { get => _palette; set { _palette = value; Invalidate(); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(_palette.Background);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        int corner = LogicalToDeviceUnits(16);
        using var shape = new GraphicsPath();
        shape.AddRoundedRectangle(new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f), new SizeF(corner, corner));
        using var fill = new SolidBrush(_palette.Panel);
        using var edge = new Pen(ContainsFocus ? _palette.AccentDim : _palette.Border);
        e.Graphics.FillPath(fill, shape);
        e.Graphics.DrawPath(edge, shape);
    }
}

/// <summary>A button that offers one choice of several in a menu with the launcher's colours.</summary>
internal sealed class ChoiceButton : Panel
{
    private readonly Button _button = Theme.Button(string.Empty);
    private readonly ContextMenuStrip _menu = new() { ShowImageMargin = false, ShowCheckMargin = false, Font = Theme.Body };
    private string[] _items = [];
    private int _index;

    public ChoiceButton(string name)
    {
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Color.Transparent;
        Margin = new Padding(0, 0, 6, 0);
        _button.Margin = Padding.Empty;
        _button.AccessibleRole = AccessibleRole.ComboBox;
        _button.AccessibleName = name;
        _button.Click += (_, _) => Open();
        _button.KeyDown += (_, e) => { if (e.KeyCode is Keys.Down or Keys.F4) { Open(); e.Handled = true; } };
        Controls.Add(_button);
    }

    public event EventHandler? Changed;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public ThemePalette Palette { get; set; } = ThemePalette.Game;

    public int Index => _index;

    public string Value => _items.Length > 0 ? _items[_index] : string.Empty;

    /// <summary>Offers other items; the chosen one stays when it is still there.</summary>
    public void SetItems(params string[] items)
    {
        string chosen = Value;
        _items = items;
        _index = Math.Max(0, Array.IndexOf(items, chosen));
        Render();
    }

    public void Choose(int index)
    {
        if (index == _index) return;
        _index = index;
        Render();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Render()
    {
        _button.Text = Value + "  ▾";
        _button.AccessibleDescription = Value;
    }

    private void Open()
    {
        while (_menu.Items.Count > 0) _menu.Items[0].Dispose();
        _menu.Renderer = new ToolStripProfessionalRenderer(new MenuColors(Palette)) { RoundedEdges = false };
        _menu.BackColor = Palette.Panel;
        for (int i = 0; i < _items.Length; i++)
        {
            int index = i;
            _menu.Items.Add(new ToolStripMenuItem(_items[i], null, (_, _) => Choose(index))
            {
                ForeColor = i == _index ? Palette.Accent : Palette.Text, Padding = new Padding(4, 3, 4, 3),
            });
        }
        _menu.Show(_button, new Point(0, _button.Height + 2));
        _menu.Items[_index].Select();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _menu.Dispose();
        base.Dispose(disposing);
    }

    private sealed class MenuColors(ThemePalette palette) : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => palette.Panel;
        public override Color MenuBorder => palette.Border;
        public override Color MenuItemBorder => palette.Border;
        public override Color MenuItemSelected => palette.Border;
        public override Color MenuItemSelectedGradientBegin => palette.Border;
        public override Color MenuItemSelectedGradientEnd => palette.Border;
    }
}

/// <summary>
/// A scrolling grid of map cards. It paints only the visible cards and its own scroll bar, because the system's scroll
/// bar and list headers ignore the launcher's colours.
/// </summary>
internal sealed class MapGrid : Control
{
    private readonly MapPictures _pictures;
    private readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    private readonly ToolTip _tips = new();
    private IReadOnlyList<MapEntry> _entries = [];
    private ThemePalette _palette = ThemePalette.Game;
    private string _emptyText = string.Empty;
    private int _scroll;
    private int _focus = -1;
    private int _anchor = -1;
    private int _hover = -1;
    private bool _hoverBadge;
    private int? _dragOffset;

    public MapGrid(MapPictures pictures)
    {
        _pictures = pictures;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.Background;
        TabStop = true;
        AccessibleRole = AccessibleRole.List;
        AccessibleName = "Maps";
    }

    public event EventHandler? SelectionChanged;

    /// <summary>The card's round button, a double click or Enter: download the map, or take it out of the queue.</summary>
    public event Action<MapEntry>? Activated;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public ThemePalette Palette
    {
        get => _palette;
        set { _palette = value; BackColor = value.Background; Invalidate(); }
    }

    public IReadOnlyList<MapEntry> Entries => _entries;

    public IReadOnlyList<MapEntry> Selected => _entries.Where(e => _selected.Contains(e.Code)).ToList();

    /// <summary>Shows other maps. The selection stays on the maps that are still shown.</summary>
    public void SetEntries(IReadOnlyList<MapEntry> entries, string emptyText)
    {
        string? focused = _focus >= 0 && _focus < _entries.Count ? _entries[_focus].Code : null;
        _entries = entries;
        _emptyText = emptyText;
        _selected.IntersectWith(entries.Select(e => e.Code));
        _focus = focused is null ? -1 : IndexOf(focused);
        _anchor = _focus;
        _hover = -1;
        ScrollTo(_scroll);
        Invalidate();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Repaints one map's card (a download's progress).</summary>
    public void InvalidateEntry(string code)
    {
        if (IndexOf(code) is >= 0 and var index) Invalidate(Rectangle.Inflate(CardBounds(index), 2, 2));
    }

    /// <summary>Selects one map and scrolls to it; null clears the selection. False when the map is not shown.</summary>
    public bool Select(string? code)
    {
        int index = code is null ? -1 : IndexOf(code);
        _selected.Clear();
        _focus = _anchor = index;
        if (index >= 0)
        {
            _selected.Add(_entries[index].Code);
            Reveal(index);
        }
        RaiseSelection();
        return index >= 0;
    }

    public void ScrollToTop() => ScrollTo(0);

    private int IndexOf(string code)
    {
        for (int i = 0; i < _entries.Count; i++)
            if (string.Equals(_entries[i].Code, code, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private void RaiseSelection()
    {
        Invalidate();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        if (_focus >= 0 && IsHandleCreated)
        {
            AccessibilityNotifyClients(AccessibleEvents.Focus, _focus);
            AccessibilityNotifyClients(AccessibleEvents.Selection, _focus);
        }
    }

    // ---- layout ----------------------------------------------------------------------------------------------------

    private int Unit(int logical) => LogicalToDeviceUnits(logical);
    private int Gap => Unit(12);
    private int BarWidth => Unit(8);
    private int UsableWidth => Math.Max(1, ClientSize.Width - BarWidth - Unit(6));
    private int Columns => Math.Max(1, (UsableWidth + Gap) / (Unit(150) + Gap));
    private int CardWidth => (UsableWidth - Gap * (Columns - 1)) / Columns;
    private int PictureHeight => CardWidth * 5 / 8;
    private int CardHeight => PictureHeight + Theme.Heading.Height + Theme.Small.Height + Unit(20);
    private int RowStep => CardHeight + Gap;
    private int ContentHeight => (_entries.Count + Columns - 1) / Columns * RowStep - (_entries.Count > 0 ? Gap : 0);
    private int MaxScroll => Math.Max(0, ContentHeight - ClientSize.Height);

    private Rectangle CardBounds(int index) =>
        new(index % Columns * (CardWidth + Gap), index / Columns * RowStep - _scroll, CardWidth, CardHeight);

    private Rectangle BadgeBounds(Rectangle card)
    {
        int size = Unit(30), inset = Unit(8);
        return new(card.Right - inset - size, card.Top + inset, size, size);
    }

    private Rectangle ThumbBounds()
    {
        if (MaxScroll == 0) return Rectangle.Empty;
        int height = Math.Max(Unit(32), (int)((long)ClientSize.Height * ClientSize.Height / ContentHeight));
        int top = (int)((long)(ClientSize.Height - height) * _scroll / MaxScroll);
        return new(ClientSize.Width - BarWidth, top, BarWidth, height);
    }

    private void ScrollTo(int value)
    {
        value = Math.Clamp(value, 0, MaxScroll);
        if (value == _scroll) return;
        _scroll = value;
        Invalidate();
    }

    private void Reveal(int index)
    {
        int top = index / Columns * RowStep;
        if (top < _scroll) ScrollTo(top);
        else if (top + CardHeight > _scroll + ClientSize.Height) ScrollTo(top + CardHeight - ClientSize.Height);
    }

    private int HitTest(Point at)
    {
        int first = Math.Max(0, _scroll / RowStep * Columns);
        for (int i = first; i < _entries.Count; i++)
        {
            Rectangle card = CardBounds(i);
            if (card.Top > ClientSize.Height) break;
            if (card.Contains(at)) return i;
        }
        return -1;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ScrollTo(_scroll);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) _pictures.Clear();
    }

    // ---- input -----------------------------------------------------------------------------------------------------

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        ScrollTo(_scroll - e.Delta * Unit(90) / SystemInformation.MouseWheelScrollDelta);
        UpdateHover(e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragOffset is { } offset)
        {
            int track = ClientSize.Height - ThumbBounds().Height;
            if (track > 0) ScrollTo((int)((long)(e.Y - offset) * MaxScroll / track));
            return;
        }
        UpdateHover(e.Location);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        UpdateHover(new Point(-1, -1));
    }

    private void UpdateHover(Point at)
    {
        int hover = HitTest(at);
        bool badge = hover >= 0 && BadgeBounds(CardBounds(hover)).Contains(at) && HasBadgeAction(_entries[hover]);
        if (hover == _hover && badge == _hoverBadge) return;
        (_hover, _hoverBadge) = (hover, badge);
        Cursor = badge ? Cursors.Hand : Cursors.Default;
        _tips.SetToolTip(this, !badge ? null : _entries[hover] switch
        {
            { Activity: MapActivity.Queued } => "Do not download",
            { State: MapState.UpdateAvailable } => "Update",
            _ => "Download",
        });
        Invalidate();
    }

    private static bool HasBadgeAction(MapEntry entry) => entry.CanDownload || entry.Activity == MapActivity.Queued;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button != MouseButtons.Left) return;
        if (MaxScroll > 0 && e.X >= ClientSize.Width - BarWidth - Unit(4))
        {
            Rectangle thumb = ThumbBounds();
            if (e.Y >= thumb.Top && e.Y < thumb.Bottom) _dragOffset = e.Y - thumb.Top;
            else ScrollTo(_scroll + (e.Y < thumb.Top ? -1 : 1) * ClientSize.Height);
            return;
        }
        int index = HitTest(e.Location);
        if (index < 0)
        {
            if (_selected.Count > 0) Select(null);
            return;
        }
        if (BadgeBounds(CardBounds(index)).Contains(e.Location) && HasBadgeAction(_entries[index]))
        {
            // The round button works on its own card and leaves the selection as it is.
            if (e.Clicks == 1) Activated?.Invoke(_entries[index]);
            return;
        }
        Choose(index, ModifierKeys);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragOffset = null;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        int index = HitTest(e.Location);
        if (e.Button != MouseButtons.Left || index < 0 || ModifierKeys != Keys.None) return;
        if (_entries[index].CanDownload && !BadgeBounds(CardBounds(index)).Contains(e.Location)) Activated?.Invoke(_entries[index]);
    }

    private void Choose(int index, Keys modifiers)
    {
        string code = _entries[index].Code;
        if ((modifiers & Keys.Shift) != 0 && _anchor >= 0)
        {
            _selected.Clear();
            for (int i = Math.Min(_anchor, index); i <= Math.Max(_anchor, index); i++) _selected.Add(_entries[i].Code);
        }
        else if ((modifiers & Keys.Control) != 0)
        {
            if (!_selected.Remove(code)) _selected.Add(code);
            _anchor = index;
        }
        else
        {
            _selected.Clear();
            _selected.Add(code);
            _anchor = index;
        }
        _focus = index;
        Reveal(index);
        RaiseSelection();
    }

    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) switch
    {
        Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown or Keys.Enter => true,
        _ => base.IsInputKey(keyData),
    };

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_entries.Count == 0) return;
        int page = Math.Max(1, ClientSize.Height / RowStep) * Columns;
        int? target = e.KeyCode switch
        {
            Keys.Left => _focus - 1,
            Keys.Right => _focus + 1,
            Keys.Up => _focus - Columns,
            Keys.Down => _focus < 0 ? 0 : _focus + Columns,
            Keys.PageUp => _focus - page,
            Keys.PageDown => _focus + page,
            Keys.Home => 0,
            Keys.End => _entries.Count - 1,
            _ => null,
        };
        if (target is { } next) Choose(Math.Clamp(next, 0, _entries.Count - 1), e.Modifiers & Keys.Shift);
        else if (e.KeyCode == Keys.Space && _focus >= 0) Choose(_focus, Keys.Control);
        else if (e.KeyCode == Keys.Enter && _focus >= 0 && HasBadgeAction(_entries[_focus])) Activated?.Invoke(_entries[_focus]);
        else if (e.KeyCode == Keys.A && e.Control)
        {
            _selected.UnionWith(_entries.Select(entry => entry.Code));
            RaiseSelection();
        }
        else return;
        e.Handled = e.SuppressKeyPress = true;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    // ---- painting --------------------------------------------------------------------------------------------------

    private const TextFormatFlags TextFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
        | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(_palette.Background);
        if (_entries.Count == 0)
        {
            TextRenderer.DrawText(g, _emptyText, Theme.Body, ClientRectangle, _palette.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        for (int i = _scroll / RowStep * Columns; i < _entries.Count; i++)
        {
            Rectangle card = CardBounds(i);
            if (card.Top >= ClientSize.Height) break;
            if (e.ClipRectangle.IntersectsWith(card)) PaintCard(g, card, i);
        }

        Rectangle thumb = ThumbBounds();
        if (!thumb.IsEmpty)
        {
            using var brush = new SolidBrush(_dragOffset is null ? _palette.Border : _palette.AccentDim);
            using var shape = Rounded(thumb, BarWidth);
            g.FillPath(brush, shape);
        }
    }

    private static GraphicsPath Rounded(Rectangle bounds, int diameter)
    {
        var path = new GraphicsPath();
        path.AddRoundedRectangle(bounds, new Size(diameter, diameter));
        return path;
    }

    private void PaintCard(Graphics g, Rectangle card, int index)
    {
        MapEntry entry = _entries[index];
        bool selected = _selected.Contains(entry.Code);
        using GraphicsPath shape = Rounded(card, Unit(14));
        using (var panel = new SolidBrush(index == _hover || selected ? _palette.Border : _palette.Panel)) g.FillPath(panel, shape);

        var picture = new Rectangle(card.X, card.Y, card.Width, PictureHeight);
        GraphicsState state = g.Save();
        g.SetClip(shape, CombineMode.Intersect);
        PaintPicture(g, picture, _pictures.Get(entry.Code), entry.Title, _palette);
        if (entry.Activity == MapActivity.Installing)
        {
            var bar = new Rectangle(picture.X, picture.Bottom - Unit(4), picture.Width, Unit(4));
            using var track = new SolidBrush(_palette.Background);
            using var fill = new SolidBrush(_palette.Accent);
            g.FillRectangle(track, bar);
            g.FillRectangle(fill, bar with { Width = (int)(bar.Width * Math.Clamp(entry.Fraction, 0, 1)) });
        }
        g.Restore(state);

        int pad = Unit(10);
        var title = new Rectangle(card.X + pad, picture.Bottom + Unit(8), card.Width - 2 * pad, Theme.Heading.Height);
        TextRenderer.DrawText(g, entry.Title, Theme.Heading, title, selected ? _palette.Accent : _palette.Text, TextFlags);
        var detail = new Rectangle(title.X, title.Bottom + Unit(2), title.Width, Theme.Small.Height);
        string text = entry.Activity != MapActivity.None ? entry.StatusText
            : entry.Collection + (entry.Size > 0 ? "  ·  " + MapBrowser.Mb(entry.Size) : string.Empty);
        TextRenderer.DrawText(g, text, Theme.Small, detail, _palette.Muted, TextFlags);

        PaintBadge(g, BadgeBounds(card), entry, index == _hover && _hoverBadge);
        if (selected || (Focused && index == _focus))
        {
            using var pen = new Pen(selected ? _palette.Accent : _palette.Muted, Unit(2));
            using GraphicsPath edge = Rounded(Rectangle.Inflate(card, -Unit(1), -Unit(1)), Unit(13));
            g.DrawPath(pen, edge);
        }
    }

    /// <summary>Fills <paramref name="bounds"/> with the picture, cropped evenly; a map without one shows its initial.</summary>
    internal static void PaintPicture(Graphics g, Rectangle bounds, Image? image, string title, ThemePalette palette)
    {
        if (image is null)
        {
            using var back = new SolidBrush(palette.Border);
            g.FillRectangle(back, bounds);
            TextRenderer.DrawText(g, title.Length > 0 ? title[..1].ToUpperInvariant() : "?", Theme.Title, bounds, palette.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            return;
        }
        float scale = Math.Max((float)bounds.Width / image.Width, (float)bounds.Height / image.Height);
        int w = Math.Min(image.Width, (int)Math.Round(bounds.Width / scale)), h = Math.Min(image.Height, (int)Math.Round(bounds.Height / scale));
        g.DrawImage(image, bounds, (image.Width - w) / 2, (image.Height - h) / 2, w, h, GraphicsUnit.Pixel);
    }

    private void PaintBadge(Graphics g, Rectangle badge, MapEntry entry, bool hover)
    {
        bool done = entry.Activity == MapActivity.None && entry.State is MapState.Downloaded or MapState.Unlisted;
        Color strong = entry.State == MapState.UpdateAvailable ? _palette.Warning : _palette.Accent;
        using (var back = new SolidBrush(hover ? strong : Color.FromArgb(215, _palette.Background))) g.FillEllipse(back, badge);
        Color ink = hover ? _palette.Background : done || entry.State == MapState.UpdateAvailable || entry.Activity != MapActivity.None ? strong : _palette.Text;
        using var pen = new Pen(ink, Math.Max(1.6f, Unit(20) / 10f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        PointF At(float x, float y) => new(badge.X + badge.Width * x, badge.Y + badge.Height * y);
        if (entry.Activity == MapActivity.Installing)
        {
            var ring = RectangleF.Inflate(badge, -badge.Width * .24f, -badge.Height * .24f);
            using var track = new Pen(_palette.Border, pen.Width);
            g.DrawEllipse(track, ring);
            g.DrawArc(pen, ring, -90, (float)(360 * Math.Clamp(entry.Fraction, 0.02, 1)));
        }
        else if (entry.Activity == MapActivity.Queued)
        {
            if (hover)
            {
                g.DrawLine(pen, At(.36f, .36f), At(.64f, .64f));
                g.DrawLine(pen, At(.64f, .36f), At(.36f, .64f));
                return;
            }
            using var dots = new SolidBrush(ink);
            float r = badge.Width * .05f;
            foreach (float x in new[] { .32f, .5f, .68f })
            {
                PointF c = At(x, .5f);
                g.FillEllipse(dots, c.X - r, c.Y - r, 2 * r, 2 * r);
            }
        }
        else if (done) g.DrawLines(pen, [At(.30f, .52f), At(.44f, .66f), At(.70f, .36f)]);
        else
        {
            g.DrawLine(pen, At(.5f, .26f), At(.5f, .60f));
            g.DrawLines(pen, [At(.35f, .47f), At(.5f, .62f), At(.65f, .47f)]);
            g.DrawLine(pen, At(.33f, .74f), At(.67f, .74f));
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }

    // ---- accessibility ---------------------------------------------------------------------------------------------

    protected override AccessibleObject CreateAccessibilityInstance() => new GridAccessible(this);

    private sealed class GridAccessible(MapGrid grid) : ControlAccessibleObject(grid)
    {
        public override int GetChildCount() => grid._entries.Count;

        public override AccessibleObject? GetChild(int index) =>
            index >= 0 && index < grid._entries.Count ? new CardAccessible(grid, this, index) : null;

        public override AccessibleObject? GetFocused() => grid.Focused ? GetChild(grid._focus) ?? this : null;

        public override AccessibleObject? HitTest(int x, int y) => GetChild(grid.HitTest(grid.PointToClient(new Point(x, y)))) ?? base.HitTest(x, y);
    }

    private sealed class CardAccessible(MapGrid grid, AccessibleObject parent, int index) : AccessibleObject
    {
        private MapEntry? Entry => index < grid._entries.Count ? grid._entries[index] : null;
        public override string? Name { get => Entry?.Title; set { } }
        public override string? Description => Entry is { } e
            ? string.Create(CultureInfo.CurrentCulture, $"{e.Collection}, {e.StatusText}{(e.Size > 0 ? ", " + MapBrowser.Mb(e.Size) : string.Empty)}") : null;
        public override AccessibleRole Role => AccessibleRole.ListItem;
        public override AccessibleObject Parent => parent;
        public override Rectangle Bounds => Entry is null ? Rectangle.Empty : grid.RectangleToScreen(grid.CardBounds(index));
        public override AccessibleStates State
        {
            get
            {
                var state = AccessibleStates.Selectable | AccessibleStates.Focusable | AccessibleStates.MultiSelectable;
                if (Entry is not { } e) return AccessibleStates.Unavailable;
                if (grid._selected.Contains(e.Code)) state |= AccessibleStates.Selected;
                if (grid.Focused && grid._focus == index) state |= AccessibleStates.Focused;
                if (!grid.ClientRectangle.IntersectsWith(grid.CardBounds(index))) state |= AccessibleStates.Offscreen;
                return state;
            }
        }
        public override string DefaultAction => "Select";
        public override void DoDefaultAction() { if (Entry is not null) grid.Choose(index, Keys.None); }
        public override void Select(AccessibleSelection flags) => DoDefaultAction();
    }
}
